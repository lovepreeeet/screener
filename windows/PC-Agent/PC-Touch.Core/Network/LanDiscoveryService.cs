using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace PCTouch.Core.Network;

/// <summary>
/// Lightweight LAN discovery responder on UDP port 49153 (responds to PCTOUCH_DISCOVER probes).
/// Works completely offline without internet or external mDNS daemon dependencies.
/// </summary>
public sealed class LanDiscoveryService : IDisposable
{
    public const int DiscoveryPort = 41953;
    private const string ProbePrefix = "PCTOUCH_DISCOVER_V1";

    private readonly string _pcId;
    private readonly string _pcName;
    private readonly int _wssPort;
    private readonly string _certFp;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;

    public LanDiscoveryService(string pcId, string pcName, int wssPort, string certFp)
    {
        _pcId = pcId;
        _pcName = pcName;
        _wssPort = wssPort;
        _certFp = certFp;
    }

    public static List<string> GetLanIpAddresses()
    {
        var candidates = new List<(int Priority, string Ip)>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            var label = $"{ni.Name} {ni.Description}".ToLowerInvariant();
            if (label.Contains("vethernet") || label.Contains("docker") || label.Contains("wsl") ||
                label.Contains("virtualbox") || label.Contains("host-only") || label.Contains("vmware") ||
                label.Contains("hyper-v") || label.Contains("loopback") || label.Contains("npcap") ||
                label.Contains("bluetooth"))
            {
                continue;
            }

            var ipProps = ni.GetIPProperties();
            bool hasGateway = ipProps.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork &&
                !g.Address.Equals(IPAddress.Any));

            foreach (var ua in ipProps.UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var ip = ua.Address.ToString();
                if (ip.StartsWith("127.") || ip.StartsWith("169.254.") || ip.StartsWith("192.168.56.")) continue;

                // Prioritize: Wi-Fi with gateway (0) > Ethernet with gateway (1) > other (2)
                int priority = hasGateway
                    ? (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1)
                    : 2;
                candidates.Add((priority, ip));
            }
        }
        return candidates
            .OrderBy(c => c.Priority)
            .Select(c => c.Ip)
            .Distinct()
            .ToList();
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _udp = new UdpClient(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        _udp.EnableBroadcast = true;
        _ = ListenLoopAsync(_cts.Token);
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        if (_udp is null) return;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var recv = await _udp.ReceiveAsync(ct);
                var msg = Encoding.UTF8.GetString(recv.Buffer).Trim();
                if (!msg.StartsWith(ProbePrefix, StringComparison.Ordinal)) continue;

                var replyObj = new
                {
                    v = 1,
                    pcId = _pcId,
                    pcName = _pcName,
                    port = _wssPort,
                    certFp = _certFp,
                    lanUrls = GetLanIpAddresses().Select(ip => $"wss://{ip}:{_wssPort}/ws").ToArray()
                };
                var bytes = JsonSerializer.SerializeToUtf8Bytes(replyObj);
                await _udp.SendAsync(bytes, recv.RemoteEndPoint, ct);
            }
            catch (OperationCanceledException) { break; }
            catch { /* Ignore transient UDP errors */ }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _udp?.Dispose();
        _cts?.Dispose();
    }
}
