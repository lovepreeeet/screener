using System.Xml.Linq;

namespace PCTouch.VirtualDisplay;

/// <summary>
/// Integrates with the MIT-licensed, SignPath production-signed Virtual-Display-Driver (MttVDD)
/// so Windows 10/11 users can use Extended Display Mode with Secure Boot ON (no Test Signing Mode).
/// </summary>
public sealed class MttVddProvider : IVirtualDisplayProvider
{
    public const string DefaultInstallDir = @"C:\VirtualDisplayDriver";
    public const string WingetPackageId = "VirtualDrivers.Virtual-Display-Driver";

    private readonly string _configPath;

    public string ProviderName => "Virtual-Display-Driver (MttVDD, MIT / SignPath-signed)";

    public MttVddProvider(string? configPath = null)
    {
        _configPath = configPath ?? Path.Combine(DefaultInstallDir, "vdd_settings.xml");
    }

    public VirtualDisplayStatus GetStatus()
    {
        var displays = EnumerateDisplays();
        int virtualCount = displays.Count(d => d.IsVirtual);
        bool dirOrXmlPresent = File.Exists(_configPath) || Directory.Exists(DefaultInstallDir);
        bool installed = virtualCount > 0 || dirOrXmlPresent;

        string details = installed
            ? (virtualCount > 0
                ? $"Active: {virtualCount} virtual monitor(s) detected."
                : "Driver files detected. Enable virtual monitor or apply Extend topology.")
            : $"Not installed. Install signed driver via: winget install --id={WingetPackageId} -e";

        return new VirtualDisplayStatus(installed, ProviderName, File.Exists(_configPath) ? _configPath : null, virtualCount, details);
    }

    public IReadOnlyList<DisplayDescriptor> EnumerateDisplays() => DisplayTopologyManager.EnumerateDisplays();
    public DesktopBounds GetVirtualDesktopBounds() => DisplayTopologyManager.GetVirtualDesktopBounds();

    public bool EnsureVirtualMonitor(int width, int height, int refreshRate, DisplayOrientation orientation, out string? message)
    {
        var status = GetStatus();
        if (!status.DriverInstalled)
        {
            message = status.Details;
            return false;
        }

        // Write desired resolution (plus both orientations) into vdd_settings.xml when writable
        try
        {
            var (tw, th, _) = DisplayTopologyManager.NormalizeResolutionForOrientation(width, height, orientation);
            var xml = BuildSettingsXml(monitorCount: 1, extraResolutions: [(tw, th, refreshRate), (1280, 720, 60), (1920, 1080, 60), (1080, 1920, 60), (2560, 1440, 60)]);
            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                File.WriteAllText(_configPath, xml);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Non-admin user cannot overwrite C:\VirtualDisplayDriver; continue with existing driver modes.
        }

        var virtualDisplay = EnumerateDisplays().FirstOrDefault(d => d.IsVirtual);
        if (virtualDisplay is not null)
        {
            return DisplayTopologyManager.ChangeResolutionAndOrientation(virtualDisplay.DeviceName, width, height, refreshRate, orientation, out message);
        }

        return DisplayTopologyManager.ApplyExtendTopology(out message);
    }

    public bool SetDisplayMode(string deviceName, int width, int height, int refreshRate, DisplayOrientation orientation, out string? message) =>
        DisplayTopologyManager.ChangeResolutionAndOrientation(deviceName, width, height, refreshRate, orientation, out message);

    public bool ExtendDesktopTopology(out string? message) => DisplayTopologyManager.ApplyExtendTopology(out message);

    public void ReleaseVirtualMonitors()
    {
        // Only switch back if a virtual monitor is currently active, so physical multi-monitor users aren't disturbed.
        if (EnumerateDisplays().Any(d => d.IsVirtual))
        {
            DisplayTopologyManager.RestoreInternalOnly(out _);
        }
    }

    /// <summary>
    /// Generates clean vdd_settings.xml compatible with VirtualDrivers/Virtual-Display-Driver.
    /// </summary>
    public static string BuildSettingsXml(int monitorCount, IEnumerable<(int Width, int Height, int RefreshRate)> extraResolutions)
    {
        var unique = extraResolutions
            .Select(r => (W: Math.Clamp(r.Width & ~1, 640, 3840), H: Math.Clamp(r.Height & ~1, 480, 3840), R: Math.Clamp(r.RefreshRate, 15, 144)))
            .Distinct()
            .ToList();

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("vdd_settings",
                new XElement("monitors",
                    new XElement("count", Math.Clamp(monitorCount, 1, 4))),
                new XElement("resolutions",
                    unique.Select(r => new XElement("resolution",
                        new XElement("width", r.W),
                        new XElement("height", r.H),
                        new XElement("refresh_rate", r.R))))
            )
        );
        return doc.Declaration + Environment.NewLine + doc.Root;
    }
}
