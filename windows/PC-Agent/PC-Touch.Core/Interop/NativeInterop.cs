using System.Runtime.InteropServices;

namespace PCTouch.Core.Interop;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct PctMonitorInfo
{
    public uint Index;
    public uint AdapterIndex;
    public uint OutputIndex;
    public int Left;
    public int Top;
    public int Width;
    public int Height;
    public int IsPrimary;
    public int RefreshRate;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string DeviceName;
}

[StructLayout(LayoutKind.Sequential)]
public struct PctCapturedFrame
{
    public nint BgraData;
    public uint StrideBytes;
    public uint Width;
    public uint Height;
    public long TimestampUs;
    public int DirtyRectCount;
    public int IsNewFrame;
    public nint D3dTexture;
}

public static class CaptureCoreNative
{
    private const string Dll = "CaptureCore.dll";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_capture_enum_monitors([Out] PctMonitorInfo[] outList, int maxCount);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint pct_capture_create(uint monitorIndex, int copyToCpu);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_capture_acquire(nint handle, uint timeoutMs, out PctCapturedFrame outFrame);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint pct_capture_get_d3d_device(nint handle);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void pct_capture_destroy(nint handle);
}

public enum PctEncoderBackend
{
    Unknown = 0,
    Nvenc = 1,
    Qsv = 2,
    Amf = 3,
    MfHw = 4,
    MfSw = 5
}

[StructLayout(LayoutKind.Sequential)]
public struct PctEncoderConfig
{
    public uint Width;
    public uint Height;
    public uint Fps;
    public uint BitrateKbps;
    public uint GopFrames;
    public int PreferHardware;
}

[StructLayout(LayoutKind.Sequential)]
public struct PctEncodedPacket
{
    public nint Data;
    public uint Size;
    public long TimestampUs;
    public int IsKeyframe;
}

public static class EncoderCoreNative
{
    private const string Dll = "EncoderCore.dll";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint pct_encoder_create(ref PctEncoderConfig config);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_encoder_get_backend(nint handle);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_encoder_encode_bgra(
        nint handle,
        nint bgraData,
        uint strideBytes,
        uint srcWidth,
        uint srcHeight,
        long timestampUs,
        out PctEncodedPacket outPacket);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_encoder_set_bitrate(nint handle, uint bitrateKbps);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void pct_encoder_request_keyframe(nint handle);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void pct_encoder_destroy(nint handle);
}

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void PctOnSdpCallback([MarshalAs(UnmanagedType.LPUTF8Str)] string type, [MarshalAs(UnmanagedType.LPUTF8Str)] string sdp, nint userData);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void PctOnIceCandidateCallback([MarshalAs(UnmanagedType.LPUTF8Str)] string candidate, [MarshalAs(UnmanagedType.LPUTF8Str)] string mid, nint userData);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void PctOnStateCallback(int state, nint userData);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void PctOnDataCallback(nint data, uint size, int isBinary, nint userData);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void PctOnKeyframeRequestCallback(nint userData);

[StructLayout(LayoutKind.Sequential)]
public struct PctWebRtcCallbacks
{
    public nint OnLocalDescription;
    public nint OnLocalCandidate;
    public nint OnStateChange;
    public nint OnInputMessage;
    public nint OnControlMessage;
    public nint OnKeyframeRequest;
    public nint UserData;
}

[StructLayout(LayoutKind.Sequential)]
public struct PctWebRtcStats
{
    public ulong BytesSent;
    public ulong BytesReceived;
    public int RttMs;
    public int State;
}

public static class WebRtcCoreNative
{
    private const string Dll = "WebRtcCore.dll";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint pct_webrtc_create([MarshalAs(UnmanagedType.LPUTF8Str)] string? iceServersCsv, ref PctWebRtcCallbacks callbacks);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_webrtc_start_offer(nint handle);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_webrtc_set_remote_answer(nint handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string sdp);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_webrtc_add_remote_candidate(
        nint handle,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string candidate,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? mid);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_webrtc_send_h264(nint handle, nint data, uint size, long timestampUs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_webrtc_send_control(nint handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string jsonUtf8);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int pct_webrtc_get_stats(nint handle, out PctWebRtcStats outStats);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void pct_webrtc_destroy(nint handle);
}
