using System.Diagnostics;
using PCTouch.Core.Interop;
using PCTouch.Core.Protocol;

namespace PCTouch.Core.Media;

/// <summary>
/// Orchestrates CaptureCore (DXGI Desktop Duplication) -> EncoderCore (Media Foundation HW H.264)
/// -> callback emitting Annex-B H.264 packets with idle dirty-rect skipping, PLI IDR forcing,
/// pause/resume support, and dynamic ABR bitrate updates.
/// </summary>
public sealed class StreamingPipeline : IDisposable
{
    private readonly uint _monitorIndex;
    private readonly Action<nint, uint, long, bool> _onPacket;
    private readonly Action<string>? _log;
    private readonly AbrController _abr;

    private CancellationTokenSource? _cts;
    private Task? _worker;
    private nint _captureHandle;
    private nint _encoderHandle;
    private volatile bool _paused;
    private volatile bool _forceKeyframe;
    private bool _disposed;
    private StreamConfig _config;

    public PctEncoderBackend ActiveBackend { get; private set; } = PctEncoderBackend.Unknown;
    public int CurrentBitrateKbps => _abr.CurrentBitrateKbps;

    public StreamingPipeline(
        uint monitorIndex,
        StreamConfig config,
        Action<nint, uint, long, bool> onPacket,
        Action<string>? log = null)
    {
        _monitorIndex = monitorIndex;
        _config = config;
        _onPacket = onPacket;
        _log = log;
        _abr = new AbrController(config.MaxBitrateKbps, 1000, Math.Max(2000, config.MaxBitrateKbps));
    }

    public void Start()
    {
        if (_worker is not null) return;
        _cts = new CancellationTokenSource();
        _worker = Task.Factory.StartNew(() => RunLoop(_cts.Token), TaskCreationOptions.LongRunning);
    }

    public void SetPaused(bool paused) => _paused = paused;
    public void RequestKeyframe() => _forceKeyframe = true;

    public void UpdateBitrateFeedback(double packetLossPct, int rttMs)
    {
        if (_abr.Update(packetLossPct, rttMs, DateTimeOffset.UtcNow) && _encoderHandle != 0)
        {
            EncoderCoreNative.pct_encoder_set_bitrate(_encoderHandle, (uint)_abr.CurrentBitrateKbps);
        }
    }

    private void RunLoop(CancellationToken ct)
    {
        try
        {
            _captureHandle = CaptureCoreNative.pct_capture_create(_monitorIndex, copyToCpu: 1);
            if (_captureHandle == 0)
            {
                _log?.Invoke($"Failed to initialize DXGI Desktop Duplication on monitor {_monitorIndex}.");
                return;
            }

            var encCfg = new PctEncoderConfig
            {
                Width = (uint)_config.Width,
                Height = (uint)_config.Height,
                Fps = (uint)_config.Fps,
                BitrateKbps = (uint)_abr.CurrentBitrateKbps,
                GopFrames = (uint)(_config.Fps * 2),
                PreferHardware = 1
            };
            _encoderHandle = EncoderCoreNative.pct_encoder_create(ref encCfg);
            if (_encoderHandle == 0)
            {
                _log?.Invoke("Failed to initialize Media Foundation H.264 encoder.");
                return;
            }

            ActiveBackend = (PctEncoderBackend)EncoderCoreNative.pct_encoder_get_backend(_encoderHandle);
            _log?.Invoke($"Streaming pipeline started: {_config.Width}x{_config.Height}@{_config.Fps}fps backend={ActiveBackend}");

            var targetFrameMs = Math.Max(1, 1000.0 / Math.Max(1, _config.Fps));
            var sw = Stopwatch.StartNew();

            while (!ct.IsCancellationRequested)
            {
                if (_paused)
                {
                    Thread.Sleep(50);
                    continue;
                }

                long frameStart = sw.ElapsedMilliseconds;
                int capRc = CaptureCoreNative.pct_capture_acquire(_captureHandle, (uint)targetFrameMs, out var frame);
                if (capRc == 2)
                {
                    // DXGI_ERROR_ACCESS_LOST (resolution change / UAC / monitor plug) -> recreate capture
                    _log?.Invoke("DXGI access lost; recreating capture session.");
                    CaptureCoreNative.pct_capture_destroy(_captureHandle);
                    Thread.Sleep(150);
                    _captureHandle = CaptureCoreNative.pct_capture_create(_monitorIndex, copyToCpu: 1);
                    if (_captureHandle == 0) return;
                    _forceKeyframe = true;
                    continue;
                }

                if (capRc == 0 && frame.IsNewFrame != 0 && frame.BgraData != 0)
                {
                    if (_forceKeyframe)
                    {
                        EncoderCoreNative.pct_encoder_request_keyframe(_encoderHandle);
                        _forceKeyframe = false;
                    }

                    int encRc = EncoderCoreNative.pct_encoder_encode_bgra(
                        _encoderHandle,
                        frame.BgraData,
                        frame.StrideBytes,
                        frame.Width,
                        frame.Height,
                        frame.TimestampUs,
                        out var packet);

                    if (encRc == 0 && packet.Data != 0 && packet.Size > 0)
                    {
                        _onPacket(packet.Data, packet.Size, packet.TimestampUs, packet.IsKeyframe != 0);
                    }
                }

                double elapsed = sw.ElapsedMilliseconds - frameStart;
                int sleepMs = (int)Math.Floor(targetFrameMs - elapsed);
                if (sleepMs > 0) Thread.Sleep(sleepMs);
            }
        }
        catch (DllNotFoundException ex)
        {
            _log?.Invoke($"Native media DLL missing: {ex.Message}");
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Streaming pipeline error: {ex.Message}");
        }
        finally
        {
            if (_encoderHandle != 0) { EncoderCoreNative.pct_encoder_destroy(_encoderHandle); _encoderHandle = 0; }
            if (_captureHandle != 0) { CaptureCoreNative.pct_capture_destroy(_captureHandle); _captureHandle = 0; }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts?.Cancel();
        try { _worker?.Wait(2000); } catch { }
        _cts?.Dispose();
    }
}
