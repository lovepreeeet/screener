namespace PCTouch.VirtualDisplay;

public enum DisplayOrientation
{
    Landscape,
    Portrait
}

public sealed record VirtualDisplayStatus(
    bool DriverInstalled,
    string ProviderName,
    string? ConfigPath,
    int ActiveVirtualMonitorCount,
    string Details
);

public sealed record DisplayDescriptor(
    string Id,
    string DeviceName,
    string FriendlyName,
    bool IsPrimary,
    bool IsVirtual,
    int X,
    int Y,
    int Width,
    int Height,
    double DpiScale,
    int RefreshRate
);

public sealed record DesktopBounds(int X, int Y, int Width, int Height);

public interface IVirtualDisplayProvider
{
    string ProviderName { get; }
    VirtualDisplayStatus GetStatus();
    IReadOnlyList<DisplayDescriptor> EnumerateDisplays();
    DesktopBounds GetVirtualDesktopBounds();
    bool EnsureVirtualMonitor(int width, int height, int refreshRate, DisplayOrientation orientation, out string? message);
    bool SetDisplayMode(string deviceName, int width, int height, int refreshRate, DisplayOrientation orientation, out string? message);
    bool ExtendDesktopTopology(out string? message);
    void ReleaseVirtualMonitors();
}
