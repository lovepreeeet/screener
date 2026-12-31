using PCTouch.Auth;
using PCTouch.Core.Interop;
using PCTouch.Core.Media;
using PCTouch.Core.Network;
using PCTouch.Core.Protocol;

var trustStore = new TrustStore();
var pairing = new PairingManager(trustStore);
var auth = new SessionAuthenticator(trustStore);

if (args.Contains("--loopback-test"))
{
    Console.WriteLine("Running PC-Touch Phase 2 native capture + encoder loopback check...");
    var monitors = new PctMonitorInfo[8];
    int count = CaptureCoreNative.pct_capture_enum_monitors(monitors, monitors.Length);
    Console.WriteLine($"Detected {count} active DXGI monitor(s).");
    for (int i = 0; i < count; i++)
    {
        Console.WriteLine($"  [{monitors[i].Index}] {monitors[i].DeviceName} {monitors[i].Width}x{monitors[i].Height} @{monitors[i].RefreshRate}Hz primary={monitors[i].IsPrimary}");
    }

    int packets = 0;
    long totalBytes = 0;
    int keyframes = 0;
    using var pipe = new StreamingPipeline(
        0,
        new StreamConfig(1280, 720, 30, 4000),
        (ptr, size, ts, isKey) =>
        {
            packets++;
            totalBytes += size;
            if (isKey) keyframes++;
        },
        msg => Console.WriteLine($"[Pipeline] {msg}"));

    pipe.Start();
    await Task.Delay(2500);
    pipe.Dispose();

    Console.WriteLine($"Loopback result: backend={pipe.ActiveBackend}, packets={packets}, keyframes={keyframes}, totalBytes={totalBytes}");
    return packets > 0 ? 0 : 1;
}

await using var server = new LanSignalingServer(
    trustStore,
    pairing,
    auth,
    onApprovePairing: pending =>
    {
        Console.WriteLine();
        Console.WriteLine($"[PAIR REQUEST] Device='{pending.DeviceName}' ({pending.Platform}) SAS={pending.Sas}");
        Console.Write("Approve pairing? (y/N): ");
        var line = Console.ReadLine();
        return Task.FromResult(string.Equals(line?.Trim(), "y", StringComparison.OrdinalIgnoreCase));
    });

server.Log += msg => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
await server.StartAsync();

var qr = pairing.CreateQrSession(server.GetLanWssUrls());
Console.WriteLine("PC-Touch Agent ready (Mode A — Local Wi-Fi).");
Console.WriteLine($"  PC Name : {trustStore.PcName} ({trustStore.PcId})");
Console.WriteLine($"  LAN URLs: {string.Join(", ", qr.LanUrls)}");
Console.WriteLine($"  Cert FP : {qr.CertFp}");
Console.WriteLine($"  Remote  : {(trustStore.RemoteAccessEnabled ? "ENABLED" : "DISABLED (default)")}");
Console.WriteLine("  Commands: [p] new QR pairing JSON  [l] list devices  [q] quit");

while (true)
{
    var input = Console.ReadLine()?.Trim().ToLowerInvariant();
    if (input == "q") break;
    if (input == "p")
    {
        var next = pairing.CreateQrSession(server.GetLanWssUrls());
        Console.WriteLine(pairing.SerializeQrPayload(next));
    }
    else if (input == "l")
    {
        foreach (var d in trustStore.GetPairedDevices())
        {
            Console.WriteLine($"  {d.PairedDeviceId} | {d.DeviceName} ({d.Platform}) | revoked={d.Revoked}");
        }
    }
}
return 0;
