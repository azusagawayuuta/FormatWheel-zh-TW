using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SkiaSharp;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace FormatWheel.Win;

/// Full-screen, opaque root of the wheel. Its background is a screenshot of the monitor, so showing it before
/// the wheel fades in looks like nothing happened. It is the drop target for the whole monitor, so a drag can
/// never "miss" while the wheel is up; the slot is chosen by direction from the wheel centre.
sealed class OverlayWindow : Window
{
    readonly OverlayModel model;
    readonly IHost host;
    readonly System.Windows.Controls.Image raw = new() { Stretch = Stretch.Fill };
    readonly System.Windows.Controls.Image backdrop = new() { Stretch = Stretch.Fill };
    readonly Grid layer = new() { Opacity = 0 };
    readonly Canvas canvas = new();
    readonly List<SkPanel> panels = new();
    IntPtr hwnd;

    Monitor? monitor;
    ScreenCapture? capture;
    /// Shown, waiting for the drag to reach it (drag mode, before the wheel appears).
    bool waiting;
    bool dragSeen, dropped;
    bool lastShift;
    bool closing;
    int session;
    DispatcherTimer? closeTimer;
    IDropTargetHelper? dropHelper;

    public bool IsShowing => IsVisible && !closing;
    public bool IsWheelOpen => model.IsOpen;
    public OverlayMode Mode => model.Mode;

    public OverlayWindow(OverlayModel model, IHost host)
    {
        this.model = model;
        this.host = host;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        AllowDrop = true;
        Background = Brushes.Black;
        Title = "格式輪盤";
        RenderOptions.SetBitmapScalingMode(backdrop, BitmapScalingMode.Linear);

        foreach (var v in model.Content.Views)
        {
            var p = new SkPanel(v);
            panels.Add(p);
            canvas.Children.Add(p);
        }
        layer.Children.Add(backdrop);
        layer.Children.Add(new Viewbox { Stretch = Stretch.Fill, Child = canvas });
        var root = new Grid { Background = Brushes.Black };
        root.Children.Add(raw);
        root.Children.Add(layer);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            Native.SetExStyle(hwnd, Native.WS_EX_TOOLWINDOW);
        };
        DragEnter += OnDragEnter;
        DragOver += OnDragOver;
        DragLeave += OnDragLeave;
        Drop += OnDrop;
        MouseLeftButtonDown += (_, _) => Clicked();
        MouseRightButtonDown += (_, _) => Close(true);
        MouseWheel += (_, e) => { if (Math.Abs(e.Delta) >= 40) model.FlipPage(); };
        KeyDown += OnKey;
        try { dropHelper = (IDropTargetHelper)new DragDropHelper(); } catch { }
    }

    /// Creates the HWND (and its OLE drop registration) up front, so the first drag is as fast as the rest.
    public void Prepare()
    {
        hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    // MARK: - Open

    /// Shift was pressed during a drag: cover the monitor, then wait for the system to route the drag here.
    public void BeginDrag()
    {
        if (IsShowing) return;
        var m = Monitor.UnderCursor();
        if (!Cover(m, activate: false)) return;
        waiting = true;
        dragSeen = dropped = false;
        var s = session;
        Native.NudgeMouse();
        // Nothing with files arrived: it wasn't a file drag. Leave quietly.
        Frames.After(0.4, () =>
        {
            if (session == s && waiting) { Log.Write("wheel: no file drag arrived"); Dismiss(); }
        });
    }

    /// Menu actions: chosen files (click) or the sample (demo).
    public void OpenAt(WheelContext context, OverlayMode mode, Monitor m, SKPoint localPoint)
    {
        if (context.Pages.Count == 0) return;
        if (IsVisible) Dismiss();
        if (!Cover(m, activate: true)) return;
        waiting = false;
        Present(context, mode, localPoint);
    }

    bool Cover(Monitor m, bool activate)
    {
        closeTimer?.Stop();
        session++;
        monitor = m;
        capture = ScreenCapture.Grab(m);
        if (capture == null) return false;
        raw.Source = capture.Raw();
        backdrop.Source = Settings.Shared.Blur ? capture.Blurred(m.Scale) : raw.Source;
        layer.Opacity = 0;
        closing = false;
        canvas.Width = m.Size.Width;
        canvas.Height = m.Size.Height;

        Prepare();
        if (activate) Native.SetExStyle(hwnd, 0, Native.WS_EX_NOACTIVATE);
        else Native.SetExStyle(hwnd, Native.WS_EX_NOACTIVATE);
        var whole = SKRect.Create(0, 0, m.Size.Width, m.Size.Height);
        WindowPlacement.Place(this, m, whole);
        ShowActivated = activate;
        if (!IsVisible) Show();
        WindowPlacement.Place(this, m, whole);
        if (activate)
        {
            Native.SetForegroundWindow(hwnd);
            Activate();
            Focus();
        }
        var s = session;
        Frames.Run(dt => s == session && Tick(dt));
        return true;
    }

    void Present(WheelContext context, OverlayMode mode, SKPoint localPoint)
    {
        var m = monitor!;
        lastShift = Native.Down(Native.VK_SHIFT);
        model.Open(context, mode, localPoint, m.Size, m.TopInset, m.BottomInset);
        var warm = System.Diagnostics.Stopwatch.StartNew();
        model.Content.Wheel.Warm(m.Scale);
        Log.Write($"wheel: baked layers in {warm.ElapsedMilliseconds}ms");
        foreach (var p in panels)
        {
            p.Place(m.Size.Height);
            p.Refresh(force: true);
        }
        FadeLayer(1, null);
    }

    // MARK: - Close

    public void Close(bool animated)
    {
        if (!IsVisible || closing) return;
        closeTimer?.Stop();
        var wasOpen = model.IsOpen;
        if (wasOpen) PaintStats.Flush(model.Mode.ToString());
        model.MarkClosed();
        waiting = false;
        closing = true;
        if (animated && wasOpen) FadeLayer(0, Hide2);
        else Hide2();
    }

    /// Leaves without any animation (nothing was shown yet).
    void Dismiss() => Close(false);

    void Hide2()
    {
        closing = false;
        Hide();
        raw.Source = null;
        backdrop.Source = null;
        capture = null;
    }

    void FadeLayer(double target, Action? done)
    {
        var s = session;
        Frames.Run(dt =>
        {
            if (s != session) return false;
            var o = layer.Opacity + Math.Sign(target - layer.Opacity) * dt / 0.12;
            o = target > layer.Opacity ? Math.Min(target, o) : Math.Max(target, o);
            layer.Opacity = o;
            if (o != target) return true;
            done?.Invoke();
            return false;
        });
    }

    void ScheduleClose(double delay)
    {
        closeTimer?.Stop();
        closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
        closeTimer.Tick += (_, _) => { closeTimer?.Stop(); Close(true); };
        closeTimer.Start();
    }

    // MARK: - Frame

    /// Self-test only: replaces the real cursor.
    public static Func<Native.POINT>? TestCursor;

    bool Tick(double dt)
    {
        if (!IsVisible) return false;
        if (!model.IsOpen || monitor == null) return !closing || layer.Opacity > 0;
        PaintStats.Frame(dt);
        var local = monitor.ToLocal(TestCursor?.Invoke() ?? Native.Cursor());
        var shift = Native.Down(Native.VK_SHIFT);
        if (shift && !lastShift) model.FlipPage();
        lastShift = shift;
        model.Tick(dt, local);
        foreach (var p in panels) p.Refresh();
        return true;
    }

    // MARK: - Drag destination

    static string[]? Files(System.Windows.IDataObject data)
    {
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) return files;
        }
        catch { }
        return null;
    }

    DragDropEffects Effect => model.IsOpen && model.CurrentOption?.Enabled == true ? DragDropEffects.Copy : DragDropEffects.None;

    void OnDragEnter(object sender, DragEventArgs e)
    {
        closeTimer?.Stop();
        if (waiting)
        {
            var files = Files(e.Data);
            if (files != null && monitor != null)
            {
                var context = Catalog.Context(files);
                if (context.Pages.Count > 0)
                {
                    waiting = false;
                    Present(context, OverlayMode.Drag, monitor.ToLocal(Native.Cursor()));
                }
            }
        }
        if (model.IsOpen && !dragSeen)
        {
            dragSeen = true;
            Log.Write("wheel: drag entered overlay");
        }
        e.Effects = Effect;
        HelperEnter(e);
        e.Handled = true;
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        closeTimer?.Stop();
        if (model.IsOpen && monitor != null) model.UpdateHover(monitor.ToLocal(Native.Cursor()));
        e.Effects = Effect;
        HelperOver(e);
        e.Handled = true;
    }

    void OnDragLeave(object sender, DragEventArgs e)
    {
        HelperLeave();
        e.Handled = true;
        // WPF also raises this when moving between inner elements; only leaving the monitor counts.
        if (monitor != null && monitor.Bounds.Contains(Native.Cursor())) return;
        if (!model.IsOpen || model.Mode != OverlayMode.Drag) return;
        Log.Write("wheel: drag exited overlay");
        ScheduleClose(0.2);
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        HelperDrop(e);
        e.Handled = true;
        if (!model.IsOpen || monitor == null) { Dismiss(); return; }
        var context = model.Context!;
        model.UpdateHover(monitor.ToLocal(Native.Cursor()));
        var option = model.CurrentOption;
        Log.Write($"wheel: drop on slot {(model.Hover?.ToString() ?? "none")} → {option?.Id ?? "nothing"}");
        if (option is not { Enabled: true })
        {
            e.Effects = DragDropEffects.None;
            Close(true);
            return;
        }
        dropped = true;
        e.Effects = DragDropEffects.Copy;
        var files = Files(e.Data) ?? context.Files.ToArray();
        var wanted = model.Wanted;
        var m = monitor;
        Close(true);
        Runner.Run(host, option, files, m, wanted);
    }

    /// The physical button went up. Normally the drop callbacks handle everything; this covers a release the
    /// system never routed here, so it still does what the highlighted slot promised.
    public void MouseReleased()
    {
        if (!IsVisible || closing) return;
        if (waiting) { Dismiss(); return; }
        if (!model.IsOpen || model.Mode != OverlayMode.Drag) return;
        var option = model.CurrentOption;
        var files = model.Context?.Files.ToList() ?? new List<string>();
        var wanted = model.Wanted;
        var m = monitor;
        var s = session;
        Frames.After(0.3, () =>
        {
            if (s != session || !model.IsOpen) return;
            var reached = dragSeen || dropped;
            Close(true);
            if (reached || option is not { Enabled: true }) return;
            // Explorer took the drop instead; only act on files that are still where they were.
            var present = files.Where(f => File.Exists(f) || Directory.Exists(f)).ToList();
            Log.Write($"wheel: drop never reached the wheel → fallback {option.Id} on {present.Count}/{files.Count} file(s)");
            if (present.Count == 0)
            {
                host.Play(SfxKind.Wasted);
                host.Banner(false, option.Title, "檔案被拖到別的地方了，這次沒轉換", m);
            }
            else Runner.Run(host, option, present, m, wanted);
        });
    }

    // MARK: - Click mode

    void Clicked()
    {
        if (!model.IsOpen || model.Mode == OverlayMode.Drag || monitor == null) return;
        var context = model.Context!;
        model.UpdateHover(monitor.ToLocal(Native.Cursor()));
        var option = model.CurrentOption;
        if (option == null) { Close(true); return; }
        if (!option.Enabled) { host.Play(SfxKind.Denied); return; }
        var m = monitor;
        var mode = model.Mode;
        var wanted = model.Wanted;
        Close(true);
        if (mode == OverlayMode.Demo) Runner.Demo(host, option, context, m);
        else Runner.Run(host, option, context.Files, m, wanted);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(true); break;
            case Key.Tab: case Key.Q: case Key.E: model.FlipPage(); break;
            case Key.Enter: case Key.Space: Clicked(); break;
            default: return;
        }
        e.Handled = true;
    }

    // MARK: - Drag image (the shell draws the dragged file's thumbnail on top of the wheel)

    void HelperEnter(DragEventArgs e)
    {
        if (dropHelper == null || e.Data is not ComDataObject com) return;
        try { var p = Native.Cursor(); dropHelper.DragEnter(hwnd, com, ref p, (int)e.Effects); } catch { }
    }

    void HelperOver(DragEventArgs e)
    {
        if (dropHelper == null) return;
        try { var p = Native.Cursor(); dropHelper.DragOver(ref p, (int)e.Effects); } catch { }
    }

    void HelperLeave()
    {
        try { dropHelper?.DragLeave(); } catch { }
    }

    void HelperDrop(DragEventArgs e)
    {
        if (dropHelper == null || e.Data is not ComDataObject com) return;
        try { var p = Native.Cursor(); dropHelper.Drop(com, ref p, (int)e.Effects); } catch { }
    }
}

[ComImport, Guid("4657278B-411B-11D2-839A-00C04FD918D0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDropTargetHelper
{
    void DragEnter(IntPtr hwndTarget, ComDataObject dataObject, ref Native.POINT pt, int effect);
    void DragLeave();
    void DragOver(ref Native.POINT pt, int effect);
    void Drop(ComDataObject dataObject, ref Native.POINT pt, int effect);
    void Show([MarshalAs(UnmanagedType.Bool)] bool show);
}

[ComImport, Guid("4657278A-411B-11D2-839A-00C04FD918D0")]
class DragDropHelper { }
