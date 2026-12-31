namespace PCTouch.Input;

public readonly record struct MonitorBounds(int X, int Y, int Width, int Height);
public readonly record struct VirtualDeskBounds(int X, int Y, int Width, int Height);
public readonly record struct NormalizedPoint(bool Inside, double Nx, double Ny);
public readonly record struct VirtualDeskPoint(int AbsX, int AbsY);

/// <summary>
/// Pure implementation matching shared/protocol/coordinate-mapping.md and
/// verified against shared/schemas/coordinate-vectors.json.
/// </summary>
public static class CoordinateMapper
{
    public static NormalizedPoint MobileToNormalized(
        double viewW, double viewH,
        double streamW, double streamH,
        double zoom, double panX, double panY,
        double touchX, double touchY)
    {
        double fitScale = Math.Min(viewW / streamW, viewH / streamH);
        double imgW = streamW * fitScale;
        double imgH = streamH * fitScale;
        double originX = (viewW - imgW) / 2.0;
        double originY = (viewH - imgH) / 2.0;

        double centerX = viewW / 2.0;
        double centerY = viewH / 2.0;

        double unzoomedX = (touchX - centerX - panX) / zoom + centerX;
        double unzoomedY = (touchY - centerY - panY) / zoom + centerY;

        double nx = (unzoomedX - originX) / imgW;
        double ny = (unzoomedY - originY) / imgH;

        bool inside = nx >= 0.0 && nx <= 1.0 && ny >= 0.0 && ny <= 1.0;
        return inside ? new NormalizedPoint(true, nx, ny) : new NormalizedPoint(false, 0, 0);
    }

    public static VirtualDeskPoint NormalizedToVirtualDesk(
        double nx, double ny,
        MonitorBounds monitor,
        VirtualDeskBounds desktop)
    {
        double pixelX = monitor.X + nx * (monitor.Width - 1);
        double pixelY = monitor.Y + ny * (monitor.Height - 1);

        int absX = (int)Math.Round(((pixelX - desktop.X) * 65535.0) / Math.Max(1, desktop.Width - 1));
        int absY = (int)Math.Round(((pixelY - desktop.Y) * 65535.0) / Math.Max(1, desktop.Height - 1));

        absX = Math.Clamp(absX, 0, 65535);
        absY = Math.Clamp(absY, 0, 65535);
        return new VirtualDeskPoint(absX, absY);
    }
}
