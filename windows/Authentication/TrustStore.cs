using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace PCTouch.Auth;

public sealed class PairedDeviceRecord
{
    public required string PairedDeviceId { get; set; }
    public required string DeviceName { get; set; }
    public required string Platform { get; set; }
    public required string PublicKeySpkiBase64 { get; set; }
    public string KeyAlg { get; set; } = "ECDSA_P256";
    public DateTimeOffset PairedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSeenUtc { get; set; }
    public bool Revoked { get; set; }
}

public sealed class TrustStoreData
{
    public int Version { get; set; } = 1;
    public string PcId { get; set; } = Guid.NewGuid().ToString();
    public string PcName { get; set; } = Environment.MachineName;
    public string PcPrivateKeyPkcs8Base64 { get; set; } = string.Empty;
    public string PcPublicKeySpkiBase64 { get; set; } = string.Empty;
    public string LanTlsPfxBase64 { get; set; } = string.Empty;
    public string LanTlsCertFingerprint { get; set; } = string.Empty;
    public bool RemoteAccessEnabled { get; set; } = false; // Mandatory default OFF
    public string? RemoteSignalingUrl { get; set; }
    public List<PairedDeviceRecord> PairedDevices { get; set; } = [];
}

public interface ITrustStoreProtector
{
    byte[] Protect(byte[] plainBytes);
    byte[] Unprotect(byte[] cipherBytes);
}

public sealed class DpapiProtector : ITrustStoreProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PC-Touch.TrustStore.v1");

    public byte[] Protect(byte[] plainBytes) =>
        ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] cipherBytes) =>
        ProtectedData.Unprotect(cipherBytes, Entropy, DataProtectionScope.CurrentUser);
}

public sealed class TrustStore
{
    private readonly object _lock = new();
    private readonly string _filePath;
    private readonly ITrustStoreProtector _protector;
    private TrustStoreData _data;

    public TrustStore(string? filePath = null, ITrustStoreProtector? protector = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PC-Touch",
            "trust.dat");
        _protector = protector ?? new DpapiProtector();
        _data = LoadOrInitialize();
    }

    public string PcId { get { lock (_lock) return _data.PcId; } }
    public string PcName { get { lock (_lock) return _data.PcName; } }
    public string PcPublicKeySpkiBase64 { get { lock (_lock) return _data.PcPublicKeySpkiBase64; } }
    public string LanTlsCertFingerprint { get { lock (_lock) return _data.LanTlsCertFingerprint; } }
    public bool RemoteAccessEnabled
    {
        get { lock (_lock) return _data.RemoteAccessEnabled; }
        set { lock (_lock) { _data.RemoteAccessEnabled = value; SaveUnsafe(); } }
    }
    public string? RemoteSignalingUrl
    {
        get { lock (_lock) return _data.RemoteSignalingUrl; }
        set { lock (_lock) { _data.RemoteSignalingUrl = value; SaveUnsafe(); } }
    }

    public ECDsa LoadPcSigningKey()
    {
        lock (_lock)
        {
            var ecdsa = ECDsa.Create();
            ecdsa.ImportPkcs8PrivateKey(Convert.FromBase64String(_data.PcPrivateKeyPkcs8Base64), out _);
            return ecdsa;
        }
    }

    public X509Certificate2 LoadLanTlsCertificate()
    {
        lock (_lock)
        {
            var raw = Convert.FromBase64String(_data.LanTlsPfxBase64);
            return X509CertificateLoader.LoadPkcs12(raw, null, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);
        }
    }

    public IReadOnlyList<PairedDeviceRecord> GetPairedDevices()
    {
        lock (_lock)
        {
            return _data.PairedDevices.Select(d => new PairedDeviceRecord
            {
                PairedDeviceId = d.PairedDeviceId,
                DeviceName = d.DeviceName,
                Platform = d.Platform,
                PublicKeySpkiBase64 = d.PublicKeySpkiBase64,
                KeyAlg = d.KeyAlg,
                PairedAtUtc = d.PairedAtUtc,
                LastSeenUtc = d.LastSeenUtc,
                Revoked = d.Revoked
            }).ToList();
        }
    }

    public PairedDeviceRecord? FindActiveDevice(string pairedDeviceId)
    {
        lock (_lock)
        {
            return _data.PairedDevices.FirstOrDefault(d => d.PairedDeviceId == pairedDeviceId && !d.Revoked);
        }
    }

    public PairedDeviceRecord AddPairedDevice(string deviceName, string platform, string pubKeySpkiBase64, string keyAlg)
    {
        lock (_lock)
        {
            var record = new PairedDeviceRecord
            {
                PairedDeviceId = Guid.NewGuid().ToString(),
                DeviceName = deviceName,
                Platform = platform,
                PublicKeySpkiBase64 = pubKeySpkiBase64,
                KeyAlg = keyAlg,
                PairedAtUtc = DateTimeOffset.UtcNow,
                LastSeenUtc = DateTimeOffset.UtcNow,
                Revoked = false
            };
            _data.PairedDevices.Add(record);
            SaveUnsafe();
            return record;
        }
    }

    public void TouchLastSeen(string pairedDeviceId)
    {
        lock (_lock)
        {
            var dev = _data.PairedDevices.FirstOrDefault(d => d.PairedDeviceId == pairedDeviceId);
            if (dev is not null)
            {
                dev.LastSeenUtc = DateTimeOffset.UtcNow;
                SaveUnsafe();
            }
        }
    }

    public bool RevokeDevice(string pairedDeviceId)
    {
        lock (_lock)
        {
            var dev = _data.PairedDevices.FirstOrDefault(d => d.PairedDeviceId == pairedDeviceId);
            if (dev is null) return false;
            dev.Revoked = true;
            SaveUnsafe();
            return true;
        }
    }

    public bool UnrevokeDevice(string pairedDeviceId)
    {
        lock (_lock)
        {
            var dev = _data.PairedDevices.FirstOrDefault(d => d.PairedDeviceId == pairedDeviceId);
            if (dev is null) return false;
            dev.Revoked = false;
            SaveUnsafe();
            return true;
        }
    }

    public bool RemoveDevice(string pairedDeviceId)
    {
        lock (_lock)
        {
            int removed = _data.PairedDevices.RemoveAll(d => d.PairedDeviceId == pairedDeviceId);
            if (removed == 0) return false;
            SaveUnsafe();
            return true;
        }
    }

    private TrustStoreData LoadOrInitialize()
    {
        if (File.Exists(_filePath))
        {
            var cipher = File.ReadAllBytes(_filePath);
            var plain = _protector.Unprotect(cipher);
            var loaded = JsonSerializer.Deserialize<TrustStoreData>(plain);
            if (loaded is not null && !string.IsNullOrEmpty(loaded.PcPrivateKeyPkcs8Base64))
            {
                return loaded;
            }
        }

        var data = new TrustStoreData();
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        data.PcPrivateKeyPkcs8Base64 = Convert.ToBase64String(ecdsa.ExportPkcs8PrivateKey());
        data.PcPublicKeySpkiBase64 = Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());

        using var tlsKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN=PC-Touch-{data.PcId[..8]}", tlsKey, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddDnsName(data.PcName);
        san.AddIpAddress(System.Net.IPAddress.Loopback);
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        data.LanTlsPfxBase64 = Convert.ToBase64String(cert.Export(X509ContentType.Pfx));
        var hash = SHA256.HashData(cert.RawData);
        data.LanTlsCertFingerprint = "SHA256:" + Convert.ToHexString(hash);

        _data = data;
        SaveUnsafe();
        return data;
    }

    private void SaveUnsafe()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.SerializeToUtf8Bytes(_data, new JsonSerializerOptions { WriteIndented = true });
        var cipher = _protector.Protect(json);
        var tmp = _filePath + ".tmp";
        File.WriteAllBytes(tmp, cipher);
        File.Move(tmp, _filePath, overwrite: true);
    }
}
