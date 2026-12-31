namespace PCTouch.VirtualDisplay;

public sealed record ModeSwitchResult(
    bool Success,
    string ActiveMode,
    DisplayDescriptor? ActiveDisplay,
    DesktopBounds VirtualDesktop,
    IReadOnlyList<DisplayDescriptor> AllDisplays,
    string Message
);

/// <summary>
/// Coordinates Mode A (Screen Mirroring) and Mode B (Extended Display) display selection,
/// guaranteeing clean fallback to primary display if no virtual display driver is installed.
/// </summary>
public sealed class VirtualDisplayManager
{
    private readonly IVirtualDisplayProvider _provider;

    public VirtualDisplayManager(IVirtualDisplayProvider? provider = null)
    {
        _provider = provider ?? new MttVddProvider();
    }

    public VirtualDisplayStatus GetStatus() => _provider.GetStatus();
    public IReadOnlyList<DisplayDescriptor> ListDisplays() => _provider.EnumerateDisplays();
    public DesktopBounds GetVirtualDesktop() => _provider.GetVirtualDesktopBounds();

    public ModeSwitchResult SwitchMode(
        string mode,
        string? monitorId = null,
        int width = 1920,
        int height = 1080,
        int refreshRate = 60,
        DisplayOrientation orientation = DisplayOrientation.Landscape)
    {
        var displays = _provider.EnumerateDisplays();
        if (string.Equals(mode, "extend", StringComparison.OrdinalIgnoreCase))
        {
            var existingVirtual = displays.FirstOrDefault(d => d.IsVirtual);
            if (existingVirtual is not null)
            {
                _provider.SetDisplayMode(existingVirtual.DeviceName, width, height, refreshRate, orientation, out var msg);
                var updated = _provider.EnumerateDisplays();
                var target = updated.FirstOrDefault(d => d.IsVirtual) ?? existingVirtual;
                return new ModeSwitchResult(true, "extend", target, _provider.GetVirtualDesktopBounds(), updated, msg ?? "Extended display active.");
            }

            if (_provider.EnsureVirtualMonitor(width, height, refreshRate, orientation, out var ensureMsg))
            {
                var updated = _provider.EnumerateDisplays();
                var target = updated.FirstOrDefault(d => d.IsVirtual) ?? updated.LastOrDefault();
                return new ModeSwitchResult(target is not null, "extend", target, _provider.GetVirtualDesktopBounds(), updated, ensureMsg ?? "Virtual display enabled.");
            }

            // Graceful fallback when driver is absent
            var primaryFallback = displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();
            return new ModeSwitchResult(
                false,
                "mirror",
                primaryFallback,
                _provider.GetVirtualDesktopBounds(),
                displays,
                ensureMsg ?? "Virtual display driver not installed. Staying in Mirror mode.");
        }

        // Mirror mode: select requested monitor or primary
        var chosen = (!string.IsNullOrWhiteSpace(monitorId)
                ? displays.FirstOrDefault(d => d.Id == monitorId)
                : null)
            ?? displays.FirstOrDefault(d => d.IsPrimary)
            ?? displays.FirstOrDefault();

        return new ModeSwitchResult(chosen is not null, "mirror", chosen, _provider.GetVirtualDesktopBounds(), displays, "Mirror mode active.");
    }

    public void CleanupOnDisconnect() => _provider.ReleaseVirtualMonitors();
}
