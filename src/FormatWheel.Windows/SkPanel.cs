using System.Windows;
using System.Windows.Controls;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace FormatWheel.Win;

/// Per-session paint and frame timings, written to the log when the wheel closes.
static class PaintStats
{
    static readonly Dictionary<string, (int n, double total, double max, int w, int h)> paints = new();
    static readonly List<double> gaps = new();

    public static void Add(string view, int w, int h, double ms)
    {
        paints.TryGetValue(view, out var s);
        paints[view] = (s.n + 1, s.total + ms, Math.Max(s.max, ms), w, h);
    }

    public static void Frame(double dt) => gaps.Add(dt * 1000);

    static readonly Dictionary<string, int> asked = new();
    public static void Asked(string view) => asked[view] = asked.GetValueOrDefault(view) + 1;

    public static void Flush(string label)
    {
        if (gaps.Count > 0)
        {
            var sorted = gaps.OrderBy(x => x).ToList();
            var slow = gaps.Count(g => g > 25);
            var parts = paints.Select(kv => $"{kv.Key} {kv.Value.w}x{kv.Value.h} asked {asked.GetValueOrDefault(kv.Key)} drew {kv.Value.n} avg {kv.Value.total / kv.Value.n:F1}ms max {kv.Value.max:F1}ms");
            Log.Write($"perf {label}: {gaps.Count} frames, median {sorted[sorted.Count / 2]:F1}ms, p95 {sorted[(int)(sorted.Count * 0.95)]:F1}ms, >25ms {slow} | {string.Join(" | ", parts)}");
        }
        paints.Clear();
        gaps.Clear();
        asked.Clear();
    }
}

/// Hosts one Core SkView inside a WPF Canvas. Core frames are y-up points; WPF is y-down DIPs.
sealed class SkPanel : SKElement
{
    public readonly SkView View;

    public SkPanel(SkView view)
    {
        View = view;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    /// Places the element from the view's frame inside a parent that is `parentHeight` points tall.
    public void Place(double parentHeight)
    {
        var f = View.Frame;
        Canvas.SetLeft(this, f.Left);
        Canvas.SetTop(this, parentHeight - f.Bottom);
        Width = Math.Max(1, f.Width);
        Height = Math.Max(1, f.Height);
        Visibility = View.Hidden ? Visibility.Collapsed : Visibility.Visible;
    }

    /// Repaints only when the view asked for it.
    public void Refresh(bool force = false)
    {
        var shouldShow = !View.Hidden;
        var vis = shouldShow ? Visibility.Visible : Visibility.Collapsed;
        if (Visibility != vis) Visibility = vis;
        if (!shouldShow) return;
        if (!force && !View.NeedsDisplay) return;
        View.NeedsDisplay = false;
        PaintStats.Asked(View.GetType().Name);
        InvalidateVisual();
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var c = e.Surface.Canvas;
        c.Clear(SKColors.Transparent);
        if (ActualWidth <= 0) return;
        c.Save();
        var scale = (float)(e.Info.Width / ActualWidth);
        c.Scale(scale);
        Snapshot.YUp(c, View.Height);
        try { View.Draw(c); }
        catch (Exception ex) { Log.Write($"draw {View.GetType().Name}: {ex.Message}"); }
        c.Restore();
        PaintStats.Add(View.GetType().Name, e.Info.Width, e.Info.Height, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
    }
}
