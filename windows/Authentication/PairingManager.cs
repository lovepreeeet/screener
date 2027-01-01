using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCTouch.Auth;

public sealed class QrPairingPayload
{
    [JsonPropertyName("v")] public int V { get; set; } = 1;
    [JsonPropertyName("pcId")] public required string PcId { get; set; }
    [JsonPropertyName("pcName")] public required string PcName { get; set; }
    [JsonPropertyName("lanUrls")] public required string[] LanUrls { get; set; }
    [JsonPropertyName("remoteUrl")] public string? RemoteUrl { get; set; }
    [JsonPropertyName("certFp")] public required string CertFp { get; set; }
    [JsonPropertyName("token")] public required string Token { get; set; }
    [JsonPropertyName("exp")] public long Exp { get; set; }
}

public sealed record PendingPairing(
    string Token,
    string DeviceName,
    string Platform,
    string MobilePubKeySpkiBase64,
    string KeyAlg,
    string Sas,
    DateTimeOffset RequestedAtUtc
);

public enum PairValidationStatus
{
    Ok,
    TokenInvalid,
    TokenExpired,
    LockedOut,
    BadPublicKey,
    UnsupportedKeyAlg
}

public sealed class PairingManager
{
    private const int TokenTtlSeconds = 120;
    private const int MaxFailedAttempts = 5;

    private readonly TrustStore _trustStore;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private string? _activeToken;
    private string? _activePin;
    private DateTimeOffset _activeTokenExp;
    private int _failedAttempts;
    private bool _tokenConsumed;

    public string? ActivePin { get { lock (_lock) return _activePin; } }

    public PairingManager(TrustStore trustStore, Func<DateTimeOffset>? clock = null)
    {
        _trustStore = trustStore;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public QrPairingPayload CreateQrSession(IEnumerable<string> lanWssUrls)
    {
        lock (_lock)
        {
            var tokenBytes = RandomNumberGenerator.GetBytes(32);
            _activeToken = Base64UrlEncode(tokenBytes);
            _activePin = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString("D6");
            _activeTokenExp = _clock().AddSeconds(TokenTtlSeconds);
            _failedAttempts = 0;
            _tokenConsumed = false;

            return new QrPairingPayload
            {
                V = 1,
                PcId = _trustStore.PcId,
                PcName = _trustStore.PcName,
                LanUrls = lanWssUrls.ToArray(),
                RemoteUrl = _trustStore.RemoteAccessEnabled ? _trustStore.RemoteSignalingUrl : null,
                CertFp = _trustStore.LanTlsCertFingerprint,
                Token = _activeToken,
                Exp = _activeTokenExp.ToUnixTimeMilliseconds()
            };
        }
    }

    public string SerializeQrPayload(QrPairingPayload payload) => JsonSerializer.Serialize(payload);

    public (PairValidationStatus Status, PendingPairing? Pending) ValidatePairRequest(
        string token,
        string deviceName,
        string platform,
        string mobilePubKeySpkiBase64,
        string keyAlg,
        string nonceC)
    {
        lock (_lock)
        {
            if (_activeToken is null || _tokenConsumed)
            {
                return (PairValidationStatus.TokenInvalid, null);
            }
            if (_failedAttempts >= MaxFailedAttempts)
            {
                return (PairValidationStatus.LockedOut, null);
            }
            if (_clock() > _activeTokenExp)
            {
                _activeToken = null;
                return (PairValidationStatus.TokenExpired, null);
            }

            var expectedToken = Encoding.UTF8.GetBytes(_activeToken);
            var expectedPin = Encoding.UTF8.GetBytes(_activePin ?? string.Empty);
            var actual = Encoding.UTF8.GetBytes(token.Trim());
            bool tokenMatch = expectedToken.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expectedToken, actual);
            bool pinMatch = expectedPin.Length == 6 && actual.Length == 6 && CryptographicOperations.FixedTimeEquals(expectedPin, actual);
            if (!tokenMatch && !pinMatch)
            {
                _failedAttempts++;
                if (_failedAttempts >= MaxFailedAttempts)
                {
                    _activeToken = null;
                    _activePin = null;
                    return (PairValidationStatus.LockedOut, null);
                }
                return (PairValidationStatus.TokenInvalid, null);
            }

            if (keyAlg != "ECDSA_P256")
            {
                return (PairValidationStatus.UnsupportedKeyAlg, null);
            }

            try
            {
                using var testKey = ECDsa.Create();
                testKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(mobilePubKeySpkiBase64), out _);
            }
            catch
            {
                return (PairValidationStatus.BadPublicKey, null);
            }

            // Single-use token: consume immediately upon valid request
            _tokenConsumed = true;
            var sas = DeriveSas(token, _trustStore.PcPublicKeySpkiBase64, mobilePubKeySpkiBase64, nonceC);
            return (PairValidationStatus.Ok, new PendingPairing(
                token, deviceName, platform, mobilePubKeySpkiBase64, keyAlg, sas, _clock()));
        }
    }

    public PairedDeviceRecord ApprovePairing(PendingPairing pending) =>
        _trustStore.AddPairedDevice(pending.DeviceName, pending.Platform, pending.MobilePubKeySpkiBase64, pending.KeyAlg);

    public static string DeriveSas(string token, string pcPubKey, string mobilePubKey, string nonceC)
    {
        var input = Encoding.UTF8.GetBytes($"pctouch-pair-v1|{token}|{pcPubKey}|{mobilePubKey}|{nonceC}");
        var hash = SHA256.HashData(input);
        uint code = BitConverter.ToUInt32(hash, 0) % 1_000_000u;
        return code.ToString("D6");
    }

    public static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
