using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PCTouch.Auth;
using PCTouch.Core.Media;
using PCTouch.Input;
using Xunit;

namespace PCTouch.Tests;

file sealed class NoopProtector : ITrustStoreProtector
{
    public byte[] Protect(byte[] plainBytes) => plainBytes;
    public byte[] Unprotect(byte[] cipherBytes) => cipherBytes;
}

file sealed class FakeInputSink : IInputSink
{
    public VirtualDeskBounds Desk { get; set; } = new(0, 0, 1920, 1080);
    public List<(int AbsX, int AbsY)> AbsMoves { get; } = [];
    public List<(byte Btn, bool Down)> Buttons { get; } = [];
    public List<(ushort Sc, bool Ext, bool Down)> Keys { get; } = [];
    public List<string> UnicodeTexts { get; } = [];

    public VirtualDeskBounds GetVirtualDeskBounds() => Desk;
    public void MoveMouseAbsolute(int absX, int absY) => AbsMoves.Add((absX, absY));
    public void MoveMouseRelative(int dx, int dy) { }
    public void SendMouseButton(byte button, bool isDown) => Buttons.Add((button, isDown));
    public void SendWheel(int deltaX, int deltaY) { }
    public void SendScancode(ushort scanCode, bool isExtended, bool isDown) => Keys.Add((scanCode, isExtended, isDown));
    public void SendUnicodeText(string text) => UnicodeTexts.Add(text);
}

public sealed class Phase2Tests
{
    [Fact]
    public void CoordinateMapper_MatchesSharedGoldenVectors()
    {
        var vectorsPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "shared", "schemas", "coordinate-vectors.json"));
        using var doc = JsonDocument.Parse(File.ReadAllText(vectorsPath));

        foreach (var vec in doc.RootElement.GetProperty("mobileToNormalized").EnumerateArray())
        {
            var inp = vec.GetProperty("input");
            var exp = vec.GetProperty("expected");
            var got = CoordinateMapper.MobileToNormalized(
                inp.GetProperty("viewW").GetDouble(),
                inp.GetProperty("viewH").GetDouble(),
                inp.GetProperty("streamW").GetDouble(),
                inp.GetProperty("streamH").GetDouble(),
                inp.GetProperty("zoom").GetDouble(),
                inp.GetProperty("panX").GetDouble(),
                inp.GetProperty("panY").GetDouble(),
                inp.GetProperty("touchX").GetDouble(),
                inp.GetProperty("touchY").GetDouble());

            Assert.Equal(exp.GetProperty("inside").GetBoolean(), got.Inside);
            if (got.Inside)
            {
                Assert.True(Math.Abs(exp.GetProperty("nx").GetDouble() - got.Nx) < 1e-6);
                Assert.True(Math.Abs(exp.GetProperty("ny").GetDouble() - got.Ny) < 1e-6);
            }
        }

        foreach (var vec in doc.RootElement.GetProperty("normalizedToVirtualDesk").EnumerateArray())
        {
            var inp = vec.GetProperty("input");
            var exp = vec.GetProperty("expected");
            var got = CoordinateMapper.NormalizedToVirtualDesk(
                inp.GetProperty("nx").GetDouble(),
                inp.GetProperty("ny").GetDouble(),
                new MonitorBounds(inp.GetProperty("monX").GetInt32(), inp.GetProperty("monY").GetInt32(), inp.GetProperty("monW").GetInt32(), inp.GetProperty("monH").GetInt32()),
                new VirtualDeskBounds(inp.GetProperty("deskX").GetInt32(), inp.GetProperty("deskY").GetInt32(), inp.GetProperty("deskW").GetInt32(), inp.GetProperty("deskH").GetInt32()));

            Assert.Equal(exp.GetProperty("absX").GetInt32(), got.AbsX);
            Assert.Equal(exp.GetProperty("absY").GetInt32(), got.AbsY);
        }
    }

    [Fact]
    public void InputDispatcher_DropsUnauthorizedAndReleasesStuckKeys()
    {
        var sink = new FakeInputSink();
        var disp = new InputDispatcher(sink, new MonitorBounds(0, 0, 1920, 1080));

        // Build POINTER_ABS left-down at center
        var ptr = new byte[16];
        ptr[0] = 1;
        ptr[1] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(ptr.AsSpan(2), (ushort)PointerAbsFlags.Down);
        ptr[4] = 1;
        BinaryPrimitives.WriteSingleLittleEndian(ptr.AsSpan(8), 0.5f);
        BinaryPrimitives.WriteSingleLittleEndian(ptr.AsSpan(12), 0.5f);

        // Must reject while unauthorized
        Assert.False(disp.ProcessPacket(ptr));
        Assert.Equal(1, disp.DroppedUnauthorizedCount);
        Assert.Empty(sink.Buttons);

        // Authorize -> accepted
        disp.IsAuthorized = true;
        Assert.True(disp.ProcessPacket(ptr));
        Assert.Single(sink.Buttons);
        Assert.True(sink.Buttons[0].Down);

        // Send Ctrl key down
        var kb = new byte[8];
        kb[0] = 1;
        kb[1] = 0x05;
        BinaryPrimitives.WriteUInt16LittleEndian(kb.AsSpan(4), 0x1D);
        kb[6] = 1; // down
        Assert.True(disp.ProcessPacket(kb));

        // Failsafe ReleaseAll must send up for both left mouse and Ctrl
        disp.ReleaseAll();
        Assert.Contains(sink.Buttons, b => b.Btn == 1 && !b.Down);
        Assert.Contains(sink.Keys, k => k.Sc == 0x1D && !k.Down);
    }

    [Fact]
    public void BinaryInputCodec_RejectsOutOfRangeAndMalformedPackets()
    {
        var badRange = new byte[16];
        badRange[0] = 1; badRange[1] = 0x01;
        BinaryPrimitives.WriteSingleLittleEndian(badRange.AsSpan(8), 1.5f); // > 1.0
        BinaryPrimitives.WriteSingleLittleEndian(badRange.AsSpan(12), 0.5f);
        Assert.False(BinaryInputCodec.TryDecode(badRange, out _));

        var badNan = new byte[16];
        badNan[0] = 1; badNan[1] = 0x01;
        BinaryPrimitives.WriteSingleLittleEndian(badNan.AsSpan(8), float.NaN);
        Assert.False(BinaryInputCodec.TryDecode(badNan, out _));

        var badVer = new byte[] { 2, 0x07, 0, 0 };
        Assert.False(BinaryInputCodec.TryDecode(badVer, out _));

        var text = Encoding.UTF8.GetBytes("hi");
        var uni = new byte[6 + text.Length];
        uni[0] = 1; uni[1] = 0x06;
        BinaryPrimitives.WriteUInt16LittleEndian(uni.AsSpan(4), (ushort)text.Length);
        text.CopyTo(uni, 6);
        Assert.True(BinaryInputCodec.TryDecode(uni, out var cmd));
        Assert.Equal("hi", ((KeyUnicodeCommand)cmd!).Text);
    }

    [Fact]
    public void PairingAndMutualAuth_EnforceExpirySingleUseLockoutAndRevocation()
    {
        var tmpFile = Path.Combine(Path.GetTempPath(), $"pctouch-test-{Guid.NewGuid():N}.dat");
        try
        {
            var now = DateTimeOffset.UtcNow;
            var store = new TrustStore(tmpFile, new NoopProtector());
            Assert.False(store.RemoteAccessEnabled); // Must default OFF

            var pairing = new PairingManager(store, () => now);
            var qr = pairing.CreateQrSession(["wss://127.0.0.1:49152/ws"]);
            Assert.Null(qr.RemoteUrl);

            using var mobileKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var mobilePub = Convert.ToBase64String(mobileKey.ExportSubjectPublicKeyInfo());
            var nonceC = PairingManager.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

            // Expired token rejected
            now = now.AddSeconds(121);
            Assert.Equal(PairValidationStatus.TokenExpired,
                pairing.ValidatePairRequest(qr.Token, "Phone", "android", mobilePub, "ECDSA_P256", nonceC).Status);

            // Fresh QR -> valid once, reused token rejected
            now = DateTimeOffset.UtcNow;
            qr = pairing.CreateQrSession(["wss://127.0.0.1:49152/ws"]);
            var (st1, pending) = pairing.ValidatePairRequest(qr.Token, "Phone", "android", mobilePub, "ECDSA_P256", nonceC);
            Assert.Equal(PairValidationStatus.Ok, st1);
            Assert.Equal(6, pending!.Sas.Length);
            Assert.Equal(PairValidationStatus.TokenInvalid,
                pairing.ValidatePairRequest(qr.Token, "Phone", "android", mobilePub, "ECDSA_P256", nonceC).Status);

            var paired = pairing.ApprovePairing(pending);

            // Mutual ECDSA P-256 auth handshake
            var auth = new SessionAuthenticator(store);
            var (ok, _, session, sigPc) = auth.BeginChallenge(paired.PairedDeviceId, store.PcId, nonceC, "mirror");
            Assert.True(ok);
            Assert.NotNull(session);
            Assert.False(session!.IsAuthorized);

            // Verify PC signature on mobile side
            using var pcPub = ECDsa.Create();
            pcPub.ImportSubjectPublicKeyInfo(Convert.FromBase64String(store.PcPublicKeySpkiBase64), out _);
            var pcBytes = SessionAuthenticator.BuildPcCanonicalBytes(session.SessionId, store.PcId, paired.PairedDeviceId, nonceC, session.NonceS);
            Assert.True(pcPub.VerifyData(pcBytes, Convert.FromBase64String(sigPc!), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

            // Sign challenge on mobile side -> authorizes session
            var mobileBytes = SessionAuthenticator.BuildMobileCanonicalBytes(session.SessionId, store.PcId, paired.PairedDeviceId, session.NonceS, nonceC);
            var sigMobile = Convert.ToBase64String(mobileKey.SignData(mobileBytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            Assert.True(auth.VerifyMobileResponse(session, sigMobile));
            Assert.True(session.IsAuthorized);

            // Replay auth_response must fail
            Assert.False(auth.VerifyMobileResponse(session, sigMobile));

            // Revoked device rejected on next session, then restored via UnrevokeDevice
            Assert.True(store.RevokeDevice(paired.PairedDeviceId));
            var (okAfterRevoke, err, _, _) = auth.BeginChallenge(paired.PairedDeviceId, store.PcId, nonceC, "mirror");
            Assert.False(okAfterRevoke);
            Assert.Equal("DEVICE_REVOKED", err);

            Assert.True(store.UnrevokeDevice(paired.PairedDeviceId));
            var (okAfterUnrevoke, _, _, _) = auth.BeginChallenge(paired.PairedDeviceId, store.PcId, nonceC, "mirror");
            Assert.True(okAfterUnrevoke);

            Assert.True(store.RemoveDevice(paired.PairedDeviceId));
            Assert.Null(store.FindActiveDevice(paired.PairedDeviceId));

            // 6-digit PIN pairing works once and is consumed immediately
            qr = pairing.CreateQrSession(["wss://127.0.0.1:41952/ws"]);
            Assert.NotNull(pairing.ActivePin);
            Assert.Equal(6, pairing.ActivePin!.Length);
            var (pinSt, pinPending) = pairing.ValidatePairRequest(pairing.ActivePin, "iPhone", "ios", mobilePub, "ECDSA_P256", nonceC);
            Assert.Equal(PairValidationStatus.Ok, pinSt);
            Assert.NotNull(pinPending);
            Assert.Equal(PairValidationStatus.TokenInvalid,
                pairing.ValidatePairRequest(pairing.ActivePin, "iPhone", "ios", mobilePub, "ECDSA_P256", nonceC).Status);
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    [Fact]
    public void AbrController_StepsDownOnLossAndUpWhenStable()
    {
        var abr = new AbrController(initialBitrateKbps: 6000, minBitrateKbps: 1000, maxBitrateKbps: 12000);
        var t0 = DateTimeOffset.UtcNow;

        Assert.True(abr.Update(packetLossPct: 5.0, rttMs: 40, t0));
        Assert.Equal(4800, abr.CurrentBitrateKbps);

        // Too soon to climb back up
        Assert.False(abr.Update(packetLossPct: 0.1, rttMs: 20, t0.AddSeconds(1)));

        // Stable >= 3s climbs +10%
        Assert.True(abr.Update(packetLossPct: 0.1, rttMs: 20, t0.AddSeconds(4)));
        Assert.Equal(5280, abr.CurrentBitrateKbps);
    }
}
