using System.Windows.Threading;
using Microsoft.Win32;
using SkiaSharp;

namespace FormatWheel.Win;

/// The resident app: tray icon, drag watcher, the overlay and the HUDs. Also the Core's IHost.
sealed class App : IHost
{
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly SoundPlayer sound = new();
    readonly BannerHud banner = new();
    readonly BusyHud busy = new();
    readonly WantedHud wantedHud = new();
    readonly OverlayModel model = new();
    OverlayWindow overlay = null!;
    Tray tray = null!;
    DispatcherTimer? watcher;

    public void Start(bool preview)
    {
        model.Host = this;
        sound.Start();
        overlay = new OverlayWindow(model, this);
        overlay.Prepare();
        tray = new Tray(this);
        StartWatcher();
        WarmIcons();
        Log.Write($"app: started, tools={Platform.ToolsDir} ffmpeg={Shell.Ffmpeg ?? "-"} soffice={Shell.Find("soffice") ?? "-"}");

        if (preview) Preview();
        else if (!Settings.Shared.Welcomed)
        {
            Settings.Shared.Welcomed = true;
            Settings.Shared.Save();
            Frames.After(0.8, ShowDemo);
        }
    }

    /// Paints the slot icons in the background so the very first wheel opens without a hitch
    /// (icon side on screen = 58 · radius/245 · monitor scale, as in WheelView).
    static void WarmIcons()
    {
        var radius = Settings.Shared.WheelSize.Radius();
        var d = Monitor.Primary().Scale;
        Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { Glyph.Warm(58 * radius / 245 * d); }
            catch (Exception e) { Log.Write("icons: warm failed " + e.Message); }
            Log.Write($"icons: warmed in {sw.ElapsedMilliseconds}ms");
        });
    }

    public void Quit()
    {
        watcher?.Stop();
        tray.Dispose();
        sound.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    // MARK: - Drag watcher

    bool wasLeft, wasShift, moved;
    Native.POINT pressAt;

    /// 60 times a second: left button held and moved, then Shift goes down → open the wheel.
    void StartWatcher()
    {
        watcher = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(15) };
        watcher.Tick += (_, _) =>
        {
            var left = Native.LeftDown();
            var shift = Native.Down(Native.VK_SHIFT);
            var p = Native.Cursor();
            if (left && !wasLeft) { pressAt = p; moved = false; }
            if (left && !moved && Math.Abs(p.X - pressAt.X) + Math.Abs(p.Y - pressAt.Y) > 6) moved = true;
            if (left && moved && shift && !wasShift && !overlay.IsShowing)
            {
                Log.Write("watch: shift during drag");
                overlay.BeginDrag();
            }
            if (!left && wasLeft) overlay.MouseReleased();
            wasLeft = left;
            wasShift = shift;
        };
        watcher.Start();
    }

    // MARK: - Actions

    public void ShowDemo()
    {
        var m = Monitor.UnderCursor();
        var sample = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "IMG_2049.HEIC");
        var context = Catalog.Context(new[] { sample });
        context.Headline = "IMG_2049.HEIC";
        context.Summary = "2.4 MB · 4032×3024 · HEIC";
        overlay.OpenAt(context, OverlayMode.Demo, m, m.Center);
    }

    /// `FormatWheel.exe --preview`: flash the demo wheel for six seconds.
    public void Preview()
    {
        ShowDemo();
        Frames.After(6, () => { if (overlay.IsWheelOpen && overlay.Mode == OverlayMode.Demo) overlay.Close(true); });
    }

    public void CloseOverlay() => overlay.Close(true);

    /// Self-test: the click-mode wheel for these files, centred on the primary monitor.
    public void OpenClick(string[] files)
    {
        var m = Monitor.Primary();
        overlay.OpenAt(Catalog.Context(files), OverlayMode.Click, m, m.Center);
    }

    public void ChooseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "選好檔案後，用滑鼠點輪盤上的格子",
            Filter = "所有檔案|*.*",
        };
        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0) return;
        var m = Monitor.UnderCursor();
        overlay.OpenAt(Catalog.Context(dialog.FileNames), OverlayMode.Click, m, m.Center);
    }

    public static bool LaunchAtLogin
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("FormatWheel") is string s && s.Contains(Environment.ProcessPath ?? "\u0000", StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("FormatWheel", $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue("FormatWheel", false);
        }
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // MARK: - IHost

    public void Play(SfxKind kind, double after = 0) => sound.Play(kind, after);
    public void BusyBegin(Guid job, string label) => busy.Begin(job, label);
    public void BusyUpdate(Guid job, double progress) => busy.Update(job, progress);
    public void BusyEnd(Guid job) => busy.End(job);
    public void Banner(bool passed, string title, string detail, object? screen) =>
        banner.Show(passed, title, detail, screen as Monitor ?? Monitor.UnderCursor());
    public void Evade(Wanted wanted, object? screen) => wantedHud.Evade(wanted, screen as Monitor ?? Monitor.UnderCursor());
    public void OnUi(Action action) => ui.BeginInvoke(action);

    // MARK: - Tools

    /// Tools ship next to the exe; a development build finds the repo's Tools folder further up.
    public static string FindTools()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var d = dir; d != null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "Tools");
            if (Directory.Exists(Path.Combine(candidate, "ffmpeg")) || Directory.Exists(Path.Combine(candidate, "LibreOffice"))) return candidate;
        }
        return Path.Combine(AppContext.BaseDirectory, "Tools");
    }

    public static SKColor TrayColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int light && light == 1) return SKColors.Black;
        }
        catch { }
        return SKColors.White;
    }
}
