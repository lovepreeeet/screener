using System.Security.Cryptography;
using System.Text;

namespace PCTouch.Auth;

public sealed class SessionContext
{
    public required string SessionId { get; init; }
    public required string PairedDeviceId { get; init; }
    public required string DeviceName { get; init; }
    public required string NonceC { get; init; }
    public required string NonceS { get; init; }
    public required string MobilePubKeySpkiBase64 { get; init; }
    public required string RequestedMode { get; init; }
    public bool IsAuthorized { get; set; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class SessionAuthenticator
{
    private readonly TrustStore _trustStore;

    public SessionAuthenticator(TrustStore trustStore)
    {
        _trustStore = trustStore;
    }

    public (bool Ok, string? ErrorCode, SessionContext? Session, string? SigPcBase64) BeginChallenge(
        string pairedDeviceId,
        string pcId,
        string nonceC,
        string requestedMode)
    {
        if (!string.Equals(pcId, _trustStore.PcId, StringComparison.Ordinal))
        {
            return (false, "AUTH_FAILED", null, null);
        }
        if (string.IsNullOrWhiteSpace(nonceC) || nonceC.Length < 22)
        {
            return (false, "INVALID_MESSAGE", null, null);
        }

        var device = _trustStore.FindActiveDevice(pairedDeviceId);
        if (device is null)
        {
            return (false, "DEVICE_REVOKED", null, null);
        }

        var sessionId = Guid.NewGuid().ToString();
        var nonceS = PairingManager.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        var canonicalPc = BuildPcCanonicalBytes(sessionId, _trustStore.PcId, pairedDeviceId, nonceC, nonceS);
        using var pcKey = _trustStore.LoadPcSigningKey();
        var sigPc = pcKey.SignData(canonicalPc, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        var session = new SessionContext
        {
            SessionId = sessionId,
            PairedDeviceId = pairedDeviceId,
            DeviceName = device.DeviceName,
            NonceC = nonceC,
            NonceS = nonceS,
            MobilePubKeySpkiBase64 = device.PublicKeySpkiBase64,
            RequestedMode = requestedMode,
            IsAuthorized = false
        };

        return (true, null, session, Convert.ToBase64String(sigPc));
    }

    public bool VerifyMobileResponse(SessionContext session, string sigMobileBase64)
    {
        if (session.IsAuthorized) return false; // Prevent replay of auth_response
        var activeDevice = _trustStore.FindActiveDevice(session.PairedDeviceId);
        if (activeDevice is null) return false; // Revoked mid-handshake

        try
        {
            using var mobileKey = ECDsa.Create();
            mobileKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(session.MobilePubKeySpkiBase64), out _);
            var sigBytes = Convert.FromBase64String(sigMobileBase64);
            var canonical = BuildMobileCanonicalBytes(
                session.SessionId, _trustStore.PcId, session.PairedDeviceId, session.NonceS, session.NonceC);

            bool ok = mobileKey.VerifyData(
                canonical, sigBytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            if (ok)
            {
                session.IsAuthorized = true;
                _trustStore.TouchLastSeen(session.PairedDeviceId);
            }
            return ok;
        }
        catch
        {
            return false;
        }
    }

    public static byte[] BuildPcCanonicalBytes(string sessionId, string pcId, string pairedDeviceId, string nonceC, string nonceS) =>
        Encoding.UTF8.GetBytes($"pctouch-auth-pc-v1|{sessionId}|{pcId}|{pairedDeviceId}|{nonceC}|{nonceS}");

    public static byte[] BuildMobileCanonicalBytes(string sessionId, string pcId, string pairedDeviceId, string nonceS, string nonceC) =>
        Encoding.UTF8.GetBytes($"pctouch-auth-mobile-v1|{sessionId}|{pcId}|{pairedDeviceId}|{nonceS}|{nonceC}");
}
