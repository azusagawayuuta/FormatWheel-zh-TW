using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SkiaSharp;

namespace FormatWheel.Win;

/// Per-frame callbacks on the UI thread (WPF's render tick, ~60 Hz).
static class Frames
{
    static readonly List<Func<double, bool>> handlers = new();
    static DateTime last;
    static bool hooked;

    /// `step(dt)` runs every frame until it returns false.
    public static void Run(Func<double, bool> step)
    {
        handlers.Add(step);
        if (hooked) return;
        hooked = true;
        last = DateTime.UtcNow;
        CompositionTarget.Rendering += OnFrame;
    }

    static void OnFrame(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var dt = Math.Min(0.1, (now - last).TotalSeconds);
        last = now;
        foreach (var h in handlers.ToArray())
            if (!h(dt)) handlers.Remove(h);
        if (handlers.Count == 0)
        {
            CompositionTarget.Rendering -= OnFrame;
            hooked = false;
        }
    }

    public static void After(double seconds, Action action)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) => { t.Stop(); action(); };
        t.Start();
    }
}

static class WindowPlacement
{
    /// Moves a WPF window onto `m` at a y-up point rect, in physical pixels. Twice, because the first move onto a
    /// monitor with another DPI makes WPF apply its own suggested size.
    public static void Place(Window w, Monitor m, SKRect frame)
    {
        var hwnd = new WindowInteropHelper(w).EnsureHandle();
        var (x, y, cw, ch) = m.ToScreen(frame);
        for (int i = 0; i < 2; i++)
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, cw, ch, Native.SWP_NOACTIVATE);
    }
}

/// A transparent, click-through, never-focused topmost window showing one SkView.
class HudWindow : Window
{
    public readonly SkPanel Panel;
    readonly Canvas canvas = new();
    double fade = 1, fadeTarget = 1, fadeSpeed = 1;
    Action? fadeDone;

    public HudWindow(SkView view)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        Title = "FormatWheel HUD";
        Panel = new SkPanel(view);
        canvas.Children.Add(Panel);
        Content = new Viewbox { Stretch = Stretch.Fill, Child = canvas };
        SourceInitialized += (_, _) =>
            Native.SetExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT);
    }

    /// Shows the view at a y-up point frame of monitor `m`.
    public void ShowAt(Monitor m, SKRect frame)
    {
        Panel.View.Frame = SKRect.Create(0, 0, frame.Width, frame.Height);
        canvas.Width = frame.Width;
        canvas.Height = frame.Height;
        Panel.Place(frame.Height);
        WindowPlacement.Place(this, m, frame);
        fadeDone = null;
        fade = fadeTarget = 1;
        Opacity = 1;
        if (!IsVisible) Show();
        WindowPlacement.Place(this, m, frame);
        Panel.Refresh(force: true);
    }

    public void FadeOut(double seconds, Action? done = null)
    {
        fadeTarget = 0;
        fadeSpeed = 1 / Math.Max(0.01, seconds);
        fadeDone = done;
        Frames.Run(dt =>
        {
            if (fadeTarget != 0) return false;
            fade = Math.Max(0, fade - dt * fadeSpeed);
            Opacity = fade;
            if (fade > 0) return true;
            Hide();
            fadeDone?.Invoke();
            return false;
        });
    }
}

/// MISSION PASSED / WASTED.
sealed class BannerHud
{
    readonly BannerView view = new();
    HudWindow? window;
    int generation;

    public void Show(bool passed, string title, string detail, Monitor m)
    {
        // Failures always show; the success splash can be switched off in the menu.
        if (passed && !Settings.Shared.Banner) return;
        window ??= new HudWindow(view);
        var size = m.Size;
        var frame = passed
            ? SKRect.Create(0, (float)(size.Height / 2 - BannerView.BandHeight / 2 + 40), size.Width, (float)BannerView.BandHeight)
            : SKRect.Create(0, 0, size.Width, size.Height);
        view.FullScreen = !passed;
        view.Configure(passed, title, detail);
        view.Progress = 0;
        window.ShowAt(m, frame);
        var gen = ++generation;
        double t = 0;
        Frames.Run(dt =>
        {
            if (gen != generation) return false;
            t += dt;
            view.Progress = Math.Min(1, t / 0.28);
            view.NeedsDisplay = true;
            window.Panel.Refresh();
            return t < 0.28;
        });
        Frames.After(passed ? 2.2 : 3.2, () =>
        {
            if (gen == generation) window.FadeOut(0.35);
        });
    }
}

/// Bottom-right "正在處理" spinner.
sealed class BusyHud
{
    readonly BusyView view = new();
    readonly BusyJobs jobs = new();
    readonly Dictionary<Guid, Guid> ids = new();
    HudWindow? window;
    bool spinning;

    public void Begin(Guid job, string label)
    {
        ids[job] = jobs.Begin(label);
        // Quick jobs never flash the spinner.
        Frames.After(0.35, () =>
        {
            if (ids.TryGetValue(job, out var id) && jobs.IsRunning(id)) Present();
        });
    }

    public void Update(Guid job, double progress)
    {
        if (!ids.TryGetValue(job, out var id)) return;
        jobs.Update(id, progress);
        Refresh();
    }

    public void End(Guid job)
    {
        if (!ids.Remove(job, out var id)) return;
        if (jobs.End(id))
        {
            spinning = false;
            window?.Hide();
        }
        else Refresh();
    }

    void Refresh()
    {
        view.Text = jobs.Text;
        view.NeedsDisplay = true;
        window?.Panel.Refresh();
    }

    void Present()
    {
        var m = Monitor.UnderCursor();
        window ??= new HudWindow(view);
        var size = BusyView.PanelSize;
        var right = (m.Work.Right - m.Bounds.Left) / m.Scale;
        var frame = SKRect.Create((float)(right - size.Width - 16), (float)(m.BottomInset + 24), size.Width, size.Height);
        view.Text = jobs.Text;
        window.ShowAt(m, frame);
        if (spinning) return;
        spinning = true;
        Frames.Run(_ =>
        {
            if (!spinning) return false;
            view.Angle += 0.14;
            view.Text = jobs.Text;
            view.NeedsDisplay = true;
            window.Panel.Refresh();
            return true;
        });
    }
}

/// After 去隱私: the stars blink under the stats panel's spot and fade out.
sealed class WantedHud
{
    readonly WantedView view = new();
    HudWindow? window;
    int generation;

    public void Evade(Wanted wanted, Monitor m)
    {
        if (wanted.Level <= 0) return;
        window ??= new HudWindow(view);
        var size = WantedView.PanelSize;
        var top = m.Size.Height - m.TopInset - 28 - StatsPanelView.PanelHeight(4) - 8;
        var frame = SKRect.Create((float)(m.Size.Width - size.Width - 28), (float)(top - size.Height), size.Width, size.Height);
        view.Show(wanted);
        view.Appear = 1;
        view.Evading = true;
        view.Caption = "已甩掉警察";
        window.ShowAt(m, frame);
        var gen = ++generation;
        double t = 0;
        Frames.Run(dt =>
        {
            if (gen != generation) return false;
            t += dt;
            view.Phase = t;
            view.NeedsDisplay = true;
            window.Panel.Refresh();
            if (t <= 1.9) return true;
            window.FadeOut(0.45);
            return false;
        });
    }
}
