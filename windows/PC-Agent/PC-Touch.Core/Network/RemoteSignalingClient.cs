using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using PCTouch.Auth;
using PCTouch.Core.Protocol;

namespace PCTouch.Core.Network;

/// <summary>
/// Outbound WSS client for Mode C (Remote Access).
/// Refuses to connect unless TrustStore.RemoteAccessEnabled is explicitly TRUE and the URL uses wss://.
/// </summary>
public sealed class RemoteSignalingClient : IAsyncDisposable
{
    private readonly TrustStore _trustStore;
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;

    public event Action<string>? Log;
    public event Action<ProtocolEnvelope>? MessageReceived;
    public bool IsConnected => _ws?.State == WebSocketState.Open;

    public RemoteSignalingClient(TrustStore trustStore)
    {
        _trustStore = trustStore;
    }

    public async Task<bool> StartIfEnabledAsync(CancellationToken ct = default)
    {
        if (!_trustStore.RemoteAccessEnabled)
        {
            Log?.Invoke("Mode C remote signaling disabled (opt-in OFF).");
            return false;
        }
        var url = _trustStore.RemoteSignalingUrl;
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
        {
            Log?.Invoke("Mode C remote signaling URL missing or insecure (must be wss://).");
            return false;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ws = new ClientWebSocket();
        await _ws.ConnectAsync(new Uri(url), _cts.Token);

        await SendAsync("hello", new
        {
            role = "pc",
            clientName = _trustStore.PcName,
            platform = "windows",
            appVersion = "0.5.0",
            deviceId = _trustStore.PcId,
            capabilities = new[] { "mode_a", "mode_b", "mode_c", "h264" }
        }, _cts.Token);

        _ = ReceiveLoopAsync(_cts.Token);
        Log?.Invoke($"Connected to remote signaling server: {url}");
        return true;
    }

    public async Task SendAsync<T>(string type, T payload, CancellationToken ct = default)
    {
        if (_ws is null || _ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(ProtocolEnvelope.Serialize(type, payload));
        await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    public Task NotifyDeviceRevokedAsync(string pairedDeviceId, CancellationToken ct = default) =>
        SendAsync("revoke_device", new { pairedDeviceId }, ct);

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        if (_ws is null) return;
        var buf = new byte[64 * 1024];
        try
        {
            while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                while (true)
                {
                    var res = await _ws.ReceiveAsync(buf, ct);
                    if (res.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buf, 0, res.Count);
                    if (res.EndOfMessage) break;
                }
                var env = JsonSerializer.Deserialize<ProtocolEnvelope>(ms.ToArray());
                if (env?.V == 1) MessageReceived?.Invoke(env);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log?.Invoke($"Remote signaling closed: {ex.Message}"); }
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_ws is not null)
        {
            try
            {
                if (_ws.State == WebSocketState.Open)
                    await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "shutdown", CancellationToken.None);
            }
            catch { }
            _ws.Dispose();
        }
        _cts?.Dispose();
    }
}
