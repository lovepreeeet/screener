using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using PCTouch.Auth;
using PCTouch.Core.Interop;
using PCTouch.Core.Media;
using PCTouch.Core.Protocol;
using PCTouch.Input;
using PCTouch.VirtualDisplay;

namespace PCTouch.Core.Network;

public sealed record ActiveSessionInfo(string SessionId, string PairedDeviceId, string DeviceName, DateTimeOffset ConnectedAtUtc);

public sealed class LanSignalingServer : IAsyncDisposable
{
    public const int DefaultPort = 41952;
    private const int MaxMessageBytes = 64 * 1024;

    private readonly TrustStore _trustStore;
    private readonly PairingManager _pairingManager;
    private readonly SessionAuthenticator _authenticator;
    private readonly VirtualDisplayManager _virtualDisplay = new();
    private readonly Func<PendingPairing, Task<bool>> _onApprovePairing;
    private readonly int _port;
    private WebApplication? _app;
    private LanDiscoveryService? _discovery;

    private readonly ConcurrentDictionary<string, SessionContext> _sessions = new();
    private readonly ConcurrentDictionary<string, WebSocket> _sockets = new();
    private readonly ConcurrentDictionary<string, nint> _peerHandles = new();
    private readonly ConcurrentDictionary<string, InputDispatcher> _dispatchers = new();
    private readonly ConcurrentDictionary<string, StreamingPipeline> _pipelines = new();
    private readonly ConcurrentDictionary<string, List<GCHandle>> _callbackPins = new();

    public event Action<ActiveSessionInfo>? SessionAuthorized;
    public event Action<string, string>? SessionEnded;
    public event Action<string>? Log;

    public int Port => _port;
    public VirtualDisplayManager VirtualDisplay => _virtualDisplay;
    public StreamConfig CurrentConfig { get; set; } = new(1920, 1080, 30, 6000);
    public IReadOnlyCollection<ActiveSessionInfo> ActiveSessions =>
        _sessions.Values.Where(s => s.IsAuthorized)
            .Select(s => new ActiveSessionInfo(s.SessionId, s.PairedDeviceId, s.DeviceName, s.CreatedAtUtc))
            .ToList();

    public LanSignalingServer(
        TrustStore trustStore,
        PairingManager pairingManager,
        SessionAuthenticator authenticator,
        Func<PendingPairing, Task<bool>> onApprovePairing,
        int port = DefaultPort)
    {
        _trustStore = trustStore;
        _pairingManager = pairingManager;
        _authenticator = authenticator;
        _onApprovePairing = onApprovePairing;
        _port = port;
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        var cert = _trustStore.LoadLanTlsCertificate();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Any, _port, lo =>
            {
                lo.UseHttps(cert);
            });
        });

        _app = builder.Build();
        _app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        _app.MapGet("/health", () => Results.Ok(new { status = "ok", pcId = _trustStore.PcId, pcName = _trustStore.PcName, v = 1 }));
        _app.MapGet("/", () => Results.Content(LoadEmbeddedText("PCTouch.Core.WebViewer.index.html"), "text/html; charset=utf-8"));
        _app.MapGet("/manifest.json", () => Results.Content(LoadEmbeddedText("PCTouch.Core.WebViewer.manifest.json"), "application/manifest+json; charset=utf-8"));
        _app.Map("/ws", HandleWebSocketAsync);

        await _app.StartAsync(ct);

        _discovery = new LanDiscoveryService(_trustStore.PcId, _trustStore.PcName, _port, _trustStore.LanTlsCertFingerprint);
        try
        {
            _discovery.Start();
        }
        catch (Exception ex)
        {
            Log?.Invoke($"LAN UDP discovery disabled ({ex.Message}); QR pairing still works.");
        }
        Log?.Invoke($"LAN WSS signaling listening on wss://0.0.0.0:{_port}/ws (cert {_trustStore.LanTlsCertFingerprint[..20]}...)");
    }

    public IEnumerable<string> GetLanWssUrls() =>
        LanDiscoveryService.GetLanIpAddresses().Select(ip => $"wss://{ip}:{_port}/ws");

    public IEnumerable<string> GetLanBrowserUrls() =>
        LanDiscoveryService.GetLanIpAddresses().Select(ip => $"https://{ip}:{_port}/");

    private static string LoadEmbeddedText(string resourceName)
    {
        var asm = typeof(LanSignalingServer).Assembly;
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded resource missing: {resourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public async Task TerminateSessionAsync(string sessionId, string reason = "owner_terminated")
    {
        if (_sockets.TryRemove(sessionId, out var ws))
        {
            try
            {
                if (ws.State == WebSocketState.Open)
                {
                    await SendJsonAsync(ws, "session_terminate", new { sessionId, reason }, CancellationToken.None);
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, reason, CancellationToken.None);
                }
            }
            catch { }
        }
        CleanupSession(sessionId, reason);
    }

    public async Task RevokeDeviceAsync(string pairedDeviceId)
    {
        _trustStore.RevokeDevice(pairedDeviceId);
        foreach (var s in _sessions.Values.Where(x => x.PairedDeviceId == pairedDeviceId).ToList())
        {
            await TerminateSessionAsync(s.SessionId, "device_revoked");
        }
    }

    private async Task HandleWebSocketAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = 400;
            return;
        }

        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        string? boundSessionId = null;
        var buffer = new byte[MaxMessageBytes];

        try
        {
            while (ws.State == WebSocketState.Open && !ctx.RequestAborted.IsCancellationRequested)
            {
                var (ok, text) = await ReceiveTextAsync(ws, buffer, ctx.RequestAborted);
                if (!ok || text is null) break;

                ProtocolEnvelope? env;
                try { env = JsonSerializer.Deserialize<ProtocolEnvelope>(text); }
                catch
                {
                    await SendErrorAsync(ws, "INVALID_MESSAGE", "Malformed JSON envelope", false, ctx.RequestAborted);
                    continue;
                }

                if (env is null || env.V != 1)
                {
                    await SendErrorAsync(ws, "UNSUPPORTED_VERSION", "Protocol version must be 1", true, ctx.RequestAborted);
                    break;
                }

                boundSessionId = await DispatchMessageAsync(ws, env, boundSessionId, ctx.RequestAborted);
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke($"WS error: {ex.Message}");
        }
        finally
        {
            if (boundSessionId is not null)
            {
                CleanupSession(boundSessionId, "user_disconnect");
            }
        }
    }

    private async Task<string?> DispatchMessageAsync(WebSocket ws, ProtocolEnvelope env, string? boundSessionId, CancellationToken ct)
    {
        var p = env.Payload;
        switch (env.Type)
        {
            case "hello":
                await SendJsonAsync(ws, "hello", new
                {
                    role = "pc",
                    clientName = _trustStore.PcName,
                    platform = "windows",
                    appVersion = "0.2.0",
                    deviceId = _trustStore.PcId,
                    capabilities = new[] { "mode_a", "h264" }
                }, ct);
                return boundSessionId;

            case "pair_request":
                var token = p.GetProperty("token").GetString() ?? "";
                var devName = p.GetProperty("deviceName").GetString() ?? "Mobile Device";
                var platform = p.GetProperty("platform").GetString() ?? "android";
                var mobilePub = p.GetProperty("mobilePubKey").GetString() ?? "";
                var keyAlg = p.GetProperty("keyAlg").GetString() ?? "";
                var nonceC = p.GetProperty("nonceC").GetString() ?? "";

                var (status, pending) = _pairingManager.ValidatePairRequest(token, devName, platform, mobilePub, keyAlg, nonceC);
                if (status != PairValidationStatus.Ok || pending is null)
                {
                    await SendJsonAsync(ws, "pair_confirm", new
                    {
                        accepted = false,
                        pcId = _trustStore.PcId,
                        reason = status.ToString()
                    }, ct);
                    return boundSessionId;
                }

                bool approved = await _onApprovePairing(pending);
                if (!approved)
                {
                    await SendJsonAsync(ws, "pair_confirm", new
                    {
                        accepted = false,
                        pcId = _trustStore.PcId,
                        sas = pending.Sas,
                        reason = "user_rejected"
                    }, ct);
                    return boundSessionId;
                }

                var paired = _pairingManager.ApprovePairing(pending);
                await SendJsonAsync(ws, "pair_confirm", new
                {
                    accepted = true,
                    pairedDeviceId = paired.PairedDeviceId,
                    pcId = _trustStore.PcId,
                    pcName = _trustStore.PcName,
                    pcPubKey = _trustStore.PcPublicKeySpkiBase64,
                    keyAlg = "ECDSA_P256",
                    sas = pending.Sas,
                    reason = (string?)null
                }, ct);
                return boundSessionId;

            case "auth_hello":
                var pdid = p.GetProperty("pairedDeviceId").GetString() ?? "";
                var pcId = p.GetProperty("pcId").GetString() ?? "";
                var authNonceC = p.GetProperty("nonceC").GetString() ?? "";
                var mode = p.GetProperty("requestedMode").GetString() ?? "mirror";

                var (ok, errCode, session, sigPc) = _authenticator.BeginChallenge(pdid, pcId, authNonceC, mode);
                if (!ok || session is null || sigPc is null)
                {
                    await SendErrorAsync(ws, errCode ?? "AUTH_FAILED", "Authentication rejected", true, ct);
                    return null;
                }

                _sessions[session.SessionId] = session;
                _sockets[session.SessionId] = ws;

                await SendJsonAsync(ws, "auth_challenge", new
                {
                    sessionId = session.SessionId,
                    nonceS = session.NonceS,
                    sigPC = sigPc,
                    iceServers = Array.Empty<object>() // LAN host-only
                }, ct);
                return session.SessionId;

            case "auth_response":
                var sid = p.GetProperty("sessionId").GetString() ?? "";
                var sigMobile = p.GetProperty("sigMobile").GetString() ?? "";
                if (!_sessions.TryGetValue(sid, out var sCtx) || !_authenticator.VerifyMobileResponse(sCtx, sigMobile))
                {
                    await SendErrorAsync(ws, "AUTH_FAILED", "Signature verification failed", true, ct);
                    if (!string.IsNullOrEmpty(sid)) CleanupSession(sid, "auth_failed");
                    return null;
                }

                Log?.Invoke($"Session authorized: {sCtx.DeviceName} ({sid[..8]})");
                SessionAuthorized?.Invoke(new ActiveSessionInfo(sid, sCtx.PairedDeviceId, sCtx.DeviceName, sCtx.CreatedAtUtc));
                TryStartWebRtcForSession(ws, sCtx);
                return sid;

            case "answer":
                if (boundSessionId is not null && _peerHandles.TryGetValue(boundSessionId, out var pcAns))
                {
                    var sdp = p.GetProperty("sdp").GetString() ?? "";
                    WebRtcCoreNative.pct_webrtc_set_remote_answer(pcAns, sdp);
                }
                return boundSessionId;

            case "ice_candidate":
                if (boundSessionId is not null && _peerHandles.TryGetValue(boundSessionId, out var pcIce))
                {
                    var cand = p.GetProperty("candidate").GetString() ?? "";
                    var mid = p.TryGetProperty("sdpMid", out var m) ? m.GetString() : null;
                    WebRtcCoreNative.pct_webrtc_add_remote_candidate(pcIce, cand, mid);
                }
                return boundSessionId;

            case "session_terminate":
                if (boundSessionId is not null)
                {
                    CleanupSession(boundSessionId, "user_disconnect");
                }
                return null;

            default:
                await SendErrorAsync(ws, "INVALID_MESSAGE", $"Unknown message type '{env.Type}'", false, ct);
                return boundSessionId;
        }
    }

    private void TryStartWebRtcForSession(WebSocket ws, SessionContext session)
    {
        try
        {
            var desk = new Win32InputSink();
            var b = desk.GetVirtualDeskBounds();
            var dispatcher = new InputDispatcher(desk, new MonitorBounds(0, 0, b.Width, b.Height))
            {
                IsAuthorized = true
            };
            _dispatchers[session.SessionId] = dispatcher;

            PctOnSdpCallback onSdp = (type, sdp, userData) =>
            {
                _ = SendJsonAsync(ws, type, new { sessionId = session.SessionId, sdp }, CancellationToken.None);
            };
            PctOnIceCandidateCallback onCand = (candidate, mid, userData) =>
            {
                _ = SendJsonAsync(ws, "ice_candidate", new
                {
                    sessionId = session.SessionId,
                    candidate,
                    sdpMid = mid,
                    sdpMLineIndex = 0
                }, CancellationToken.None);
            };
            PctOnStateCallback onState = (state, userData) =>
            {
                Log?.Invoke($"WebRTC [{session.SessionId[..8]}] state={state}");
                if (state == 2 && _peerHandles.TryGetValue(session.SessionId, out var activePc))
                {
                    var pipe = _pipelines.GetOrAdd(session.SessionId, _ => new StreamingPipeline(
                        0,
                        CurrentConfig,
                        (dataPtr, size, tsUs, isKey) =>
                        {
                            if (session.IsAuthorized && _peerHandles.TryGetValue(session.SessionId, out var pc))
                            {
                                WebRtcCoreNative.pct_webrtc_send_h264(pc, dataPtr, size, tsUs);
                            }
                        },
                        msg => Log?.Invoke($"[Pipe {session.SessionId[..8]}] {msg}")));
                    pipe.Start();
                }
                else if (state is 3 or 4 or 5)
                {
                    dispatcher.ReleaseAll();
                    if (_pipelines.TryRemove(session.SessionId, out var oldPipe)) oldPipe.Dispose();
                }
            };
            PctOnDataCallback onInput = (dataPtr, size, isBinary, userData) =>
            {
                if (isBinary == 0 || size == 0 || !session.IsAuthorized) return;
                unsafe
                {
                    var span = new ReadOnlySpan<byte>((void*)dataPtr, (int)size);
                    dispatcher.ProcessPacket(span);
                }
            };
            PctOnDataCallback onControl = (dataPtr, size, isBinary, userData) =>
            {
                if (isBinary != 0 || size == 0 || !session.IsAuthorized) return;
                try
                {
                    var json = Marshal.PtrToStringUTF8(dataPtr, (int)size);
                    if (string.IsNullOrEmpty(json)) return;
                    var env = JsonSerializer.Deserialize<ProtocolEnvelope>(json);
                    if (env?.V != 1) return;
                    if (env.Type == "stream_pause" && _pipelines.TryGetValue(session.SessionId, out var p1))
                    {
                        p1.SetPaused(env.Payload.GetProperty("paused").GetBoolean());
                    }
                    else if (env.Type == "request_keyframe" && _pipelines.TryGetValue(session.SessionId, out var p2))
                    {
                        p2.RequestKeyframe();
                    }
                    else if (env.Type == "select_mode" && _peerHandles.TryGetValue(session.SessionId, out var pcMode))
                    {
                        var mode = env.Payload.GetProperty("mode").GetString() ?? "mirror";
                        var monId = env.Payload.TryGetProperty("monitorId", out var mId) ? mId.GetString() : null;
                        int vw = env.Payload.TryGetProperty("virtualWidth", out var vwEl) ? vwEl.GetInt32() : CurrentConfig.Width;
                        int vh = env.Payload.TryGetProperty("virtualHeight", out var vhEl) ? vhEl.GetInt32() : CurrentConfig.Height;
                        var orientStr = env.Payload.TryGetProperty("orientation", out var oEl) ? oEl.GetString() : "landscape";
                        var orient = string.Equals(orientStr, "portrait", StringComparison.OrdinalIgnoreCase)
                            ? DisplayOrientation.Portrait : DisplayOrientation.Landscape;

                        var res = _virtualDisplay.SwitchMode(mode, monId, vw, vh, CurrentConfig.Fps, orient);
                        if (res.ActiveDisplay is not null)
                        {
                            dispatcher.ActiveMonitor = new MonitorBounds(
                                res.ActiveDisplay.X, res.ActiveDisplay.Y, res.ActiveDisplay.Width, res.ActiveDisplay.Height);
                        }
                        var displayListMsg = ProtocolEnvelope.Serialize("display_list", new
                        {
                            mode = res.ActiveMode,
                            activeMonitorId = res.ActiveDisplay?.Id ?? "display-0",
                            virtualDesktop = new { x = res.VirtualDesktop.X, y = res.VirtualDesktop.Y, width = res.VirtualDesktop.Width, height = res.VirtualDesktop.Height },
                            monitors = res.AllDisplays.Select(d => new
                            {
                                id = d.Id,
                                name = d.FriendlyName,
                                isPrimary = d.IsPrimary,
                                isVirtual = d.IsVirtual,
                                x = d.X,
                                y = d.Y,
                                width = d.Width,
                                height = d.Height,
                                dpiScale = d.DpiScale,
                                refreshRate = d.RefreshRate
                            }).ToArray()
                        });
                        WebRtcCoreNative.pct_webrtc_send_control(pcMode, displayListMsg);
                        if (!res.Success)
                        {
                            var errMsg = ProtocolEnvelope.Serialize("control_error", new { code = "VIRTUAL_DISPLAY_UNAVAILABLE", message = res.Message });
                            WebRtcCoreNative.pct_webrtc_send_control(pcMode, errMsg);
                        }
                    }
                    else if (env.Type == "ping" && _peerHandles.TryGetValue(session.SessionId, out var pcPing))
                    {
                        long seq = env.Payload.GetProperty("seq").GetInt64();
                        var pong = ProtocolEnvelope.Serialize("pong", new { seq, recvTs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
                        WebRtcCoreNative.pct_webrtc_send_control(pcPing, pong);
                    }
                }
                catch { }
            };
            PctOnKeyframeRequestCallback onKey = _ =>
            {
                if (_pipelines.TryGetValue(session.SessionId, out var pipe)) pipe.RequestKeyframe();
            };

            var pins = new List<GCHandle>
            {
                GCHandle.Alloc(onSdp),
                GCHandle.Alloc(onCand),
                GCHandle.Alloc(onState),
                GCHandle.Alloc(onInput),
                GCHandle.Alloc(onControl),
                GCHandle.Alloc(onKey)
            };
            _callbackPins[session.SessionId] = pins;

            var cbs = new PctWebRtcCallbacks
            {
                OnLocalDescription = Marshal.GetFunctionPointerForDelegate(onSdp),
                OnLocalCandidate = Marshal.GetFunctionPointerForDelegate(onCand),
                OnStateChange = Marshal.GetFunctionPointerForDelegate(onState),
                OnInputMessage = Marshal.GetFunctionPointerForDelegate(onInput),
                OnControlMessage = Marshal.GetFunctionPointerForDelegate(onControl),
                OnKeyframeRequest = Marshal.GetFunctionPointerForDelegate(onKey),
                UserData = 0
            };

            var handle = WebRtcCoreNative.pct_webrtc_create("", ref cbs);
            if (handle != 0)
            {
                _peerHandles[session.SessionId] = handle;
                WebRtcCoreNative.pct_webrtc_start_offer(handle);
            }
        }
        catch (DllNotFoundException ex)
        {
            Log?.Invoke($"Native WebRtcCore.dll not yet built: {ex.Message}");
        }
    }

    private void CleanupSession(string sessionId, string reason)
    {
        if (_pipelines.TryRemove(sessionId, out var pipe))
        {
            pipe.Dispose();
        }
        _virtualDisplay.CleanupOnDisconnect();
        if (_dispatchers.TryRemove(sessionId, out var d))
        {
            d.IsAuthorized = false;
            d.ReleaseAll();
        }
        if (_peerHandles.TryRemove(sessionId, out var h) && h != 0)
        {
            WebRtcCoreNative.pct_webrtc_destroy(h);
        }
        if (_callbackPins.TryRemove(sessionId, out var pins))
        {
            foreach (var g in pins) g.Free();
        }
        _sockets.TryRemove(sessionId, out _);
        if (_sessions.TryRemove(sessionId, out _))
        {
            SessionEnded?.Invoke(sessionId, reason);
            Log?.Invoke($"Session closed [{sessionId[..8]}]: {reason}");
        }
    }

    private static async Task<(bool Ok, string? Text)> ReceiveTextAsync(WebSocket ws, byte[] buffer, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        while (true)
        {
            var res = await ws.ReceiveAsync(buffer, ct);
            if (res.MessageType == WebSocketMessageType.Close) return (false, null);
            ms.Write(buffer, 0, res.Count);
            if (ms.Length > MaxMessageBytes) return (false, null);
            if (res.EndOfMessage) break;
        }
        return (true, Encoding.UTF8.GetString(ms.ToArray()));
    }

    private static async Task SendJsonAsync<T>(WebSocket ws, string type, T payload, CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open) return;
        var json = ProtocolEnvelope.Serialize(type, payload);
        var bytes = Encoding.UTF8.GetBytes(json);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    private static Task SendErrorAsync(WebSocket ws, string code, string message, bool fatal, CancellationToken ct) =>
        SendJsonAsync(ws, "error", new { code, message, fatal }, ct);

    public async ValueTask DisposeAsync()
    {
        _discovery?.Dispose();
        foreach (var sid in _sessions.Keys.ToList())
        {
            await TerminateSessionAsync(sid, "shutdown");
        }
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
