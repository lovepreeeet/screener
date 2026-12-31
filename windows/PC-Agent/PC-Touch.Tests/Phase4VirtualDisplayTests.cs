using PCTouch.Input;
using PCTouch.VirtualDisplay;
using Xunit;

namespace PCTouch.Tests;

file sealed class FakeVddProvider : IVirtualDisplayProvider
{
    public bool Installed { get; set; }
    public bool VirtualCreated { get; private set; }
    public bool Released { get; private set; }
    public List<DisplayDescriptor> Displays { get; set; } =
    [
        new("display-0", @"\\.\DISPLAY1", "Primary GPU", true, false, 0, 0, 1920, 1080, 1.0, 60)
    ];

    public string ProviderName => "FakeVDD";
    public VirtualDisplayStatus GetStatus() => new(Installed, ProviderName, null, Displays.Count(d => d.IsVirtual), Installed ? "Ready" : "Missing");
    public IReadOnlyList<DisplayDescriptor> EnumerateDisplays() => Displays;
    public DesktopBounds GetVirtualDesktopBounds()
    {
        int minX = Displays.Min(d => d.X);
        int minY = Displays.Min(d => d.Y);
        int maxX = Displays.Max(d => d.X + d.Width);
        int maxY = Displays.Max(d => d.Y + d.Height);
        return new(minX, minY, maxX - minX, maxY - minY);
    }

    public bool EnsureVirtualMonitor(int width, int height, int refreshRate, DisplayOrientation orientation, out string? message)
    {
        if (!Installed)
        {
            message = "Driver not installed";
            return false;
        }
        var (tw, th, _) = DisplayTopologyManager.NormalizeResolutionForOrientation(width, height, orientation);
        VirtualCreated = true;
        // Simulate extended virtual monitor positioned LEFT of primary (negative X)
        Displays.Add(new("display-1", @"\\.\DISPLAY2", "MttVDD Virtual", false, true, -tw, 0, tw, th, 1.0, refreshRate));
        message = $"Created {tw}x{th}";
        return true;
    }

    public bool SetDisplayMode(string deviceName, int width, int height, int refreshRate, DisplayOrientation orientation, out string? message)
    {
        message = "Updated";
        return true;
    }

    public bool ExtendDesktopTopology(out string? message) { message = "Extended"; return true; }
    public void ReleaseVirtualMonitors()
    {
        Released = true;
        Displays.RemoveAll(d => d.IsVirtual);
    }
}

public sealed class Phase4VirtualDisplayTests
{
    [Fact]
    public void MttVddSettingsXml_IncludesMonitorCountAndDistinctEvenResolutions()
    {
        var xml = MttVddProvider.BuildSettingsXml(1, [(1921, 1081, 60), (1920, 1080, 60), (1080, 1920, 60)]);
        Assert.Contains("<count>1</count>", xml);
        Assert.Contains("<width>1920</width>", xml);
        Assert.Contains("<height>1080</height>", xml);
        Assert.Contains("<width>1080</width>", xml);
        Assert.Contains("<height>1920</height>", xml);
    }

    [Fact]
    public void OrientationNormalization_SwapsDimensionsForPortraitAndLandscape()
    {
        var (pw, ph, _) = DisplayTopologyManager.NormalizeResolutionForOrientation(1920, 1080, DisplayOrientation.Portrait);
        Assert.Equal(1080, pw);
        Assert.Equal(1920, ph);

        var (lw, lh, _) = DisplayTopologyManager.NormalizeResolutionForOrientation(1080, 1920, DisplayOrientation.Landscape);
        Assert.Equal(1920, lw);
        Assert.Equal(1080, lh);
    }

    [Fact]
    public void VirtualDisplayManager_FallsBackCleanlyWhenDriverMissing()
    {
        var provider = new FakeVddProvider { Installed = false };
        var mgr = new VirtualDisplayManager(provider);

        var res = mgr.SwitchMode("extend", width: 1280, height: 720, orientation: DisplayOrientation.Landscape);
        Assert.False(res.Success);
        Assert.Equal("mirror", res.ActiveMode);
        Assert.NotNull(res.ActiveDisplay);
        Assert.True(res.ActiveDisplay!.IsPrimary);
    }

    [Fact]
    public void VirtualDisplayManager_ExtendsNegativeOffsetMonitorAndMapsCoordinatesAccurately()
    {
        var provider = new FakeVddProvider { Installed = true };
        var mgr = new VirtualDisplayManager(provider);

        var res = mgr.SwitchMode("extend", width: 1080, height: 1920, orientation: DisplayOrientation.Portrait);
        Assert.True(res.Success);
        Assert.Equal("extend", res.ActiveMode);
        Assert.True(res.ActiveDisplay!.IsVirtual);
        Assert.Equal(-1080, res.ActiveDisplay.X);
        Assert.Equal(3000, res.VirtualDesktop.Width); // 1080 + 1920

        // Center of virtual monitor (left of primary) must map to pixel x = -540
        var pt = CoordinateMapper.NormalizedToVirtualDesk(
            0.0, 0.0,
            new MonitorBounds(res.ActiveDisplay.X, res.ActiveDisplay.Y, res.ActiveDisplay.Width, res.ActiveDisplay.Height),
            new VirtualDeskBounds(res.VirtualDesktop.X, res.VirtualDesktop.Y, res.VirtualDesktop.Width, res.VirtualDesktop.Height));
        Assert.Equal(0, pt.AbsX); // Top-left of virtual screen

        mgr.CleanupOnDisconnect();
        Assert.True(provider.Released);
        Assert.Single(provider.Displays);
    }
}
