namespace PCTouch.Input;

public interface IInputSink
{
    VirtualDeskBounds GetVirtualDeskBounds();
    void MoveMouseAbsolute(int absX, int absY);
    void MoveMouseRelative(int dx, int dy);
    void SendMouseButton(byte button, bool isDown);
    void SendWheel(int deltaX, int deltaY);
    void SendScancode(ushort scanCode, bool isExtended, bool isDown);
    void SendUnicodeText(string text);
}

/// <summary>
/// Authorization-gated input dispatcher with stuck-key / stuck-button failsafe.
/// Rejects ALL packets unless IsAuthorized == true.
/// </summary>
public sealed class InputDispatcher
{
    private readonly IInputSink _sink;
    private readonly object _lock = new();
    private readonly HashSet<byte> _heldButtons = [];
    private readonly HashSet<(ushort ScanCode, bool IsExtended)> _heldKeys = [];

    public MonitorBounds ActiveMonitor { get; set; }
    public bool IsAuthorized { get; set; }
    public long DroppedUnauthorizedCount { get; private set; }
    public long DroppedInvalidCount { get; private set; }

    public InputDispatcher(IInputSink sink, MonitorBounds activeMonitor)
    {
        _sink = sink;
        ActiveMonitor = activeMonitor;
    }

    public bool ProcessPacket(ReadOnlySpan<byte> packet)
    {
        if (!IsAuthorized)
        {
            DroppedUnauthorizedCount++;
            return false;
        }
        if (!BinaryInputCodec.TryDecode(packet, out var command) || command is null)
        {
            DroppedInvalidCount++;
            return false;
        }

        lock (_lock)
        {
            switch (command)
            {
                case PointerAbsCommand abs:
                    var desk = _sink.GetVirtualDeskBounds();
                    var pt = CoordinateMapper.NormalizedToVirtualDesk(abs.Nx, abs.Ny, ActiveMonitor, desk);
                    _sink.MoveMouseAbsolute(pt.AbsX, pt.AbsY);
                    if (abs.Flags.HasFlag(PointerAbsFlags.Cancel))
                    {
                        ReleaseAllUnsafe();
                    }
                    else
                    {
                        if (abs.Flags.HasFlag(PointerAbsFlags.Down) && abs.Button is >= 1 and <= 5)
                        {
                            _heldButtons.Add(abs.Button);
                            _sink.SendMouseButton(abs.Button, true);
                        }
                        if (abs.Flags.HasFlag(PointerAbsFlags.Up) && abs.Button is >= 1 and <= 5)
                        {
                            _heldButtons.Remove(abs.Button);
                            _sink.SendMouseButton(abs.Button, false);
                        }
                    }
                    return true;

                case PointerRelCommand rel:
                    _sink.MoveMouseRelative((int)Math.Round(rel.Dx), (int)Math.Round(rel.Dy));
                    return true;

                case MouseButtonCommand mb:
                    if (mb.Action == 0)
                    {
                        _heldButtons.Remove(mb.Button);
                        _sink.SendMouseButton(mb.Button, false);
                    }
                    else if (mb.Action == 1)
                    {
                        _heldButtons.Add(mb.Button);
                        _sink.SendMouseButton(mb.Button, true);
                    }
                    else if (mb.Action == 2)
                    {
                        _sink.SendMouseButton(mb.Button, true);
                        _sink.SendMouseButton(mb.Button, false);
                    }
                    else if (mb.Action == 3)
                    {
                        _sink.SendMouseButton(mb.Button, true);
                        _sink.SendMouseButton(mb.Button, false);
                        _sink.SendMouseButton(mb.Button, true);
                        _sink.SendMouseButton(mb.Button, false);
                    }
                    return true;

                case WheelScrollCommand wh:
                    _sink.SendWheel((int)Math.Round(wh.DeltaX), (int)Math.Round(wh.DeltaY));
                    return true;

                case KeyScancodeCommand kb:
                    var key = (kb.ScanCode, kb.IsExtended);
                    if (kb.IsDown) _heldKeys.Add(key);
                    else _heldKeys.Remove(key);
                    _sink.SendScancode(kb.ScanCode, kb.IsExtended, kb.IsDown);
                    return true;

                case KeyUnicodeCommand u:
                    _sink.SendUnicodeText(u.Text);
                    return true;

                case ReleaseAllCommand:
                    ReleaseAllUnsafe();
                    return true;

                default:
                    return false;
            }
        }
    }

    public void ReleaseAll()
    {
        lock (_lock) ReleaseAllUnsafe();
    }

    private void ReleaseAllUnsafe()
    {
        foreach (var btn in _heldButtons.ToArray())
        {
            _sink.SendMouseButton(btn, false);
        }
        _heldButtons.Clear();

        foreach (var (sc, ext) in _heldKeys.ToArray())
        {
            _sink.SendScancode(sc, ext, false);
        }
        _heldKeys.Clear();
    }
}
