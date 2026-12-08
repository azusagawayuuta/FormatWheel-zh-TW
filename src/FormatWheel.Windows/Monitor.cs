using SkiaSharp;

namespace FormatWheel.Win;

/// One display, in physical pixels, with its scale (1.0 = 96 DPI). Core works in points = pixels / Scale, y up.
sealed record Monitor(IntPtr Handle, Native.RECT Bounds, Native.RECT Work, double Scale)
{
    public static Monitor At(Native.POINT p) => From(Native.MonitorFromPoint(p, Native.MONITOR_DEFAULTTONEAREST));
    public static Monitor UnderCursor() => At(Native.Cursor());
    public static Monitor Primary() => From(Native.MonitorFromPoint(default, Native.MONITOR_DEFAULTTOPRIMARY));

    static Monitor From(IntPtr h)
    {
        var info = new Native.MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFOEX>() };
        Native.GetMonitorInfo(h, ref info);
        double scale = 1;
        if (Native.GetDpiForMonitor(h, 0, out var dx, out _) == 0 && dx > 0) scale = dx / 96.0;
        return new Monitor(h, info.rcMonitor, info.rcWork, scale);
    }

    /// Size in points.
    public SKSize Size => new((float)(Bounds.Width / Scale), (float)(Bounds.Height / Scale));
    /// Taskbar (or other appbar) bands, in points.
    public double TopInset => Math.Max(0, Work.Top - Bounds.Top) / Scale;
    public double BottomInset => Math.Max(0, Bounds.Bottom - Work.Bottom) / Scale;

    /// Screen pixel → monitor-local point, y up.
    public SKPoint ToLocal(Native.POINT p) => new((float)((p.X - Bounds.Left) / Scale), (float)((Bounds.Bottom - p.Y) / Scale));
    public SKPoint Center => new(Size.Width / 2, Size.Height / 2);

    /// A y-up rect in points → screen pixels (left, top, width, height).
    public (int X, int Y, int W, int H) ToScreen(SKRect r) => (
        Bounds.Left + (int)Math.Round(r.Left * Scale),
        Bounds.Bottom - (int)Math.Round(r.Bottom * Scale),
        (int)Math.Round(r.Width * Scale),
        (int)Math.Round(r.Height * Scale));
}
