using System.Buffers.Binary;
using System.Text;

namespace PCTouch.Input;

public enum InputPacketType : byte
{
    PointerAbs = 0x01,
    PointerRel = 0x02,
    MouseButton = 0x03,
    WheelScroll = 0x04,
    KeyScancode = 0x05,
    KeyUnicode = 0x06,
    ReleaseAll = 0x07
}

[Flags]
public enum PointerAbsFlags : ushort
{
    None = 0,
    Move = 1 << 0,
    Down = 1 << 1,
    Up = 1 << 2,
    Cancel = 1 << 3
}

public abstract record InputCommand;
public sealed record PointerAbsCommand(PointerAbsFlags Flags, byte Button, float Nx, float Ny) : InputCommand;
public sealed record PointerRelCommand(float Dx, float Dy) : InputCommand;
public sealed record MouseButtonCommand(byte Button, byte Action) : InputCommand; // action: 0=up,1=down,2=click,3=dblclick
public sealed record WheelScrollCommand(float DeltaX, float DeltaY) : InputCommand;
public sealed record KeyScancodeCommand(ushort ScanCode, bool IsExtended, bool IsDown, byte Modifiers) : InputCommand;
public sealed record KeyUnicodeCommand(string Text) : InputCommand;
public sealed record ReleaseAllCommand : InputCommand;

/// <summary>
/// Strict little-endian binary decoder matching shared/protocol/datachannel-v1.md.
/// </summary>
public static class BinaryInputCodec
{
    public const byte ProtocolVersion = 1;
    public const int MaxUnicodeBytes = 256;
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public static bool TryDecode(ReadOnlySpan<byte> data, out InputCommand? command)
    {
        command = null;
        if (data.Length < 4 || data[0] != ProtocolVersion) return false;

        var type = (InputPacketType)data[1];
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(2, 2));

        switch (type)
        {
            case InputPacketType.PointerAbs:
                if (data.Length != 16) return false;
                byte btn = data[4];
                float nx = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(8, 4));
                float ny = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(12, 4));
                if (!float.IsFinite(nx) || !float.IsFinite(ny)) return false;
                if (nx < 0f || nx > 1f || ny < 0f || ny > 1f) return false;
                command = new PointerAbsCommand((PointerAbsFlags)flags, btn, nx, ny);
                return true;

            case InputPacketType.PointerRel:
                if (data.Length != 12) return false;
                float dx = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(4, 4));
                float dy = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(8, 4));
                if (!float.IsFinite(dx) || !float.IsFinite(dy)) return false;
                dx = Math.Clamp(dx, -2000f, 2000f);
                dy = Math.Clamp(dy, -2000f, 2000f);
                command = new PointerRelCommand(dx, dy);
                return true;

            case InputPacketType.MouseButton:
                if (data.Length != 8) return false;
                if (data[4] is < 1 or > 5 || data[5] > 3) return false;
                command = new MouseButtonCommand(data[4], data[5]);
                return true;

            case InputPacketType.WheelScroll:
                if (data.Length != 12) return false;
                float wx = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(4, 4));
                float wy = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(8, 4));
                if (!float.IsFinite(wx) || !float.IsFinite(wy)) return false;
                command = new WheelScrollCommand(Math.Clamp(wx, -1200f, 1200f), Math.Clamp(wy, -1200f, 1200f));
                return true;

            case InputPacketType.KeyScancode:
                if (data.Length != 8) return false;
                ushort sc = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(4, 2));
                byte act = data[6];
                if (act > 1) return false;
                command = new KeyScancodeCommand(sc, (flags & 1) != 0, act == 1, data[7]);
                return true;

            case InputPacketType.KeyUnicode:
                if (data.Length < 6) return false;
                ushort byteLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(4, 2));
                if (byteLen == 0 || byteLen > MaxUnicodeBytes || data.Length != 6 + byteLen) return false;
                try
                {
                    string text = StrictUtf8.GetString(data.Slice(6, byteLen));
                    command = new KeyUnicodeCommand(text);
                    return true;
                }
                catch (DecoderFallbackException)
                {
                    return false;
                }

            case InputPacketType.ReleaseAll:
                if (data.Length != 4) return false;
                command = new ReleaseAllCommand();
                return true;

            default:
                return false;
        }
    }
}
