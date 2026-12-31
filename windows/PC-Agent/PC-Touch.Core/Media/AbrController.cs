namespace PCTouch.Core.Media;

/// <summary>
/// Lightweight AIMD Adaptive Bitrate (ABR) controller driven by RTCP/WebRTC feedback.
/// </summary>
public sealed class AbrController
{
    public int MinBitrateKbps { get; }
    public int MaxBitrateKbps { get; set; }
    public int CurrentBitrateKbps { get; private set; }
    private DateTimeOffset _lastIncreaseUtc = DateTimeOffset.UtcNow;

    public AbrController(int initialBitrateKbps = 6000, int minBitrateKbps = 1000, int maxBitrateKbps = 20000)
    {
        MinBitrateKbps = minBitrateKbps;
        MaxBitrateKbps = maxBitrateKbps;
        CurrentBitrateKbps = Math.Clamp(initialBitrateKbps, minBitrateKbps, maxBitrateKbps);
    }

    /// <summary>
    /// Update target bitrate based on measured loss percentage and RTT (ms).
    /// Returns true if target bitrate changed.
    /// </summary>
    public bool Update(double packetLossPct, int rttMs, DateTimeOffset nowUtc)
    {
        int prev = CurrentBitrateKbps;
        if (packetLossPct > 3.0 || rttMs > 180)
        {
            CurrentBitrateKbps = Math.Max(MinBitrateKbps, (int)Math.Round(CurrentBitrateKbps * 0.80));
            _lastIncreaseUtc = nowUtc;
        }
        else if (packetLossPct < 0.5 && rttMs is >= 0 and < 80 && (nowUtc - _lastIncreaseUtc).TotalSeconds >= 3.0)
        {
            CurrentBitrateKbps = Math.Min(MaxBitrateKbps, (int)Math.Round(CurrentBitrateKbps * 1.10));
            _lastIncreaseUtc = nowUtc;
        }
        return CurrentBitrateKbps != prev;
    }
}
