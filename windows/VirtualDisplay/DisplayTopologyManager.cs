using System.Runtime.InteropServices;

namespace PCTouch.VirtualDisplay;

/// <summary>
/// Real Win32 Display Topology Manager using EnumDisplayDevicesW, EnumDisplaySettingsW,
/// ChangeDisplaySettingsExW, and SetDisplayConfig (CCD API) for Extended Display Mode.
/// </summary>
public static class DisplayTopologyManager
{
    private const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001;
    private const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004;
    private const int ENUM_CURRENT_SETTINGS = -1;

    private const int DM_PELSWIDTH = 0x00080000;
    private const int DM_PELSHEIGHT = 0x00100000;
    private const int DM_DISPLAYFREQUENCY = 0x00400000;
    private const int DM_DISPLAYORIENTATION = 0x00000080;

    private const uint DMDO_DEFAULT = 0;
    private const uint DMDO_90 = 1;
    private const uint DMDO_270 = 3;

    private const uint CDS_UPDATEREGISTRY = 0x00000001;
    private const uint CDS_RESET = 0x40000000;
    private const int DISP_CHANGE_SUCCESSFUL = 0;

    private const uint SDC_APPLY = 0x00000080;
    private const uint SDC_TOPOLOGY_EXTEND = 0x00000004;
    private const uint SDC_TOPOLOGY_INTERNAL = 0x00000001;

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    private static readonly string[] VirtualAdapterHints =
    [
        "MttVDD",
        "Virtual Display Driver",
        "Indirect Display",
        "IddSampleDriver",
        "PC-Touch Virtual"
    ];

    public static bool IsVirtualAdapterName(string? adapterString)
    {
        if (string.IsNullOrWhiteSpace(adapterString)) return false;
        return VirtualAdapterHints.Any(h => adapterString.Contains(h, StringComparison.OrdinalIgnoreCase));
    }

    public static (int TargetW, int TargetH, uint WinOrientation) NormalizeResolutionForOrientation(
        int width, int height, DisplayOrientation orientation)
    {
        int w = Math.Clamp(width & ~1, 640, 3840);
        int h = Math.Clamp(height & ~1, 480, 3840);
        if (orientation == DisplayOrientation.Portrait && w > h)
        {
            return (h, w, DMDO_DEFAULT);
        }
        if (orientation == DisplayOrientation.Landscape && h > w)
        {
            return (h, w, DMDO_DEFAULT);
        }
        return (w, h, DMDO_DEFAULT);
    }

    public static DesktopBounds GetVirtualDesktopBounds() => new(
        GetSystemMetrics(SM_XVIRTUALSCREEN),
        GetSystemMetrics(SM_YVIRTUALSCREEN),
        Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN)),
        Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN)));

    public static IReadOnlyList<DisplayDescriptor> EnumerateDisplays()
    {
        var list = new List<DisplayDescriptor>();
        for (uint i = 0; i < 16; i++)
        {
            var dev = new DISPLAY_DEVICEW { cb = Marshal.SizeOf<DISPLAY_DEVICEW>() };
            if (!EnumDisplayDevicesW(null, i, ref dev, 0)) break;
            if ((dev.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

            var dm = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
            if (!EnumDisplaySettingsW(dev.DeviceName, ENUM_CURRENT_SETTINGS, ref dm)) continue;

            bool isPrimary = (dev.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;
            bool isVirtual = IsVirtualAdapterName(dev.DeviceString);
            list.Add(new DisplayDescriptor(
                Id: $"display-{i}",
                DeviceName: dev.DeviceName,
                FriendlyName: string.IsNullOrWhiteSpace(dev.DeviceString) ? dev.DeviceName : dev.DeviceString,
                IsPrimary: isPrimary,
                IsVirtual: isVirtual,
                X: dm.dmPositionX,
                Y: dm.dmPositionY,
                Width: (int)dm.dmPelsWidth,
                Height: (int)dm.dmPelsHeight,
                DpiScale: 1.0,
                RefreshRate: dm.dmDisplayFrequency > 0 ? (int)dm.dmDisplayFrequency : 60
            ));
        }
        return list;
    }

    public static bool ApplyExtendTopology(out string? message)
    {
        int rc = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_TOPOLOGY_EXTEND | SDC_APPLY);
        if (rc == 0)
        {
            message = "Extended desktop topology applied.";
            return true;
        }
        message = $"SetDisplayConfig(EXTEND) returned Win32 error {rc}.";
        return false;
    }

    public static bool RestoreInternalOnly(out string? message)
    {
        int rc = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_TOPOLOGY_INTERNAL | SDC_APPLY);
        if (rc == 0)
        {
            message = "Restored primary display topology.";
            return true;
        }
        message = $"SetDisplayConfig(INTERNAL) returned Win32 error {rc}.";
        return false;
    }

    public static bool ChangeResolutionAndOrientation(
        string deviceName, int width, int height, int refreshRate, DisplayOrientation orientation, out string? message)
    {
        var dm = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
        if (!EnumDisplaySettingsW(deviceName, ENUM_CURRENT_SETTINGS, ref dm))
        {
            message = $"Unable to read display settings for {deviceName}.";
            return false;
        }

        var (tw, th, dmdo) = NormalizeResolutionForOrientation(width, height, orientation);
        dm.dmPelsWidth = (uint)tw;
        dm.dmPelsHeight = (uint)th;
        dm.dmDisplayFrequency = (uint)Math.Clamp(refreshRate, 15, 144);
        dm.dmDisplayOrientation = dmdo;
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_DISPLAYORIENTATION;

        int rc = ChangeDisplaySettingsExW(deviceName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY | CDS_RESET, IntPtr.Zero);
        if (rc == DISP_CHANGE_SUCCESSFUL)
        {
            message = $"Applied {tw}x{th}@{dm.dmDisplayFrequency}Hz on {deviceName}.";
            return true;
        }

        // Retry without explicit orientation flag if driver supports exact rotated mode directly
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
        rc = ChangeDisplaySettingsExW(deviceName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY | CDS_RESET, IntPtr.Zero);
        if (rc == DISP_CHANGE_SUCCESSFUL)
        {
            message = $"Applied {tw}x{th}@{dm.dmDisplayFrequency}Hz on {deviceName}.";
            return true;
        }

        message = $"ChangeDisplaySettingsExW({deviceName}, {tw}x{th}@{refreshRate}) returned {rc}.";
        return false;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string lpszDeviceName, ref DEVMODEW lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(
        uint numPathArrayElements, IntPtr pathArray,
        uint numModeInfoArrayElements, IntPtr modeInfoArray,
        uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICEW
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODEW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }
}
