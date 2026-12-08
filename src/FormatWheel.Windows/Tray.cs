using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using SkiaSharp;

namespace FormatWheel.Win;

/// Tray icon + menu, mirroring the Mac menu-bar menu.
sealed class Tray : IDisposable
{
    readonly App app;
    readonly NotifyIcon icon;
    readonly ContextMenuStrip menu = new() { ShowImageMargin = true, ShowCheckMargin = true };

    public Tray(App app)
    {
        this.app = app;
        icon = new NotifyIcon
        {
            Icon = MakeIcon(),
            Text = "格式輪盤：拖著檔案按 ⇧ Shift",
            ContextMenuStrip = menu,
            Visible = true,
        };
        menu.Opening += (_, _) => Build();
        Build();
        icon.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            // Left click opens the same menu, like the Mac status item.
            typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(icon, null);
        };
    }

    static Icon MakeIcon()
    {
        var side = Math.Max(16, SystemInformation.SmallIconSize.Width);
        using var ms = new MemoryStream(Icons.TrayPng(side, App.TrayColor()));
        using var bmp = new Bitmap(ms);
        return Icon.FromHandle(bmp.GetHicon());
    }

    void Build()
    {
        var items = menu.Items;
        items.Clear();
        items.Add(Disabled("格式輪盤"));
        items.Add(Disabled("拖著檔案按 ⇧ Shift 撥出輪盤"));
        items.Add(new ToolStripSeparator());
        items.Add(Item("看看效果（演示）", app.ShowDemo));
        items.Add(Item("選擇檔案開啟輪盤…", app.ChooseFiles));
        items.Add(new ToolStripSeparator());

        var recent = new ToolStripMenuItem("最近轉換（點選在檔案總管中顯示）");
        foreach (var path in Recents.Items)
        {
            var folder = Platform.DisplayName(Path.GetDirectoryName(path) ?? path);
            var exists = File.Exists(path) || Directory.Exists(path);
            var entry = Item($"{Path.GetFileName(path)}  —  {folder}", () => Reveal(path));
            entry.Enabled = exists;
            if (exists) entry.Image = FileIcon(path);
            recent.DropDownItems.Add(entry);
        }
        if (Recents.Items.Count == 0) recent.DropDownItems.Add(Disabled("還沒有轉換過檔案"));
        items.Add(recent);
        items.Add(new ToolStripSeparator());

        var crews = new ToolStripMenuItem("角色配色");
        foreach (var crew in Enums.Crews)
        {
            var c = crew;
            var entry = Item(crew.Title(), () => { Settings.Shared.Crew = c; Saved(); app.ShowDemo(); });
            entry.Checked = Settings.Shared.Crew == crew;
            entry.Image = Swatch(crew.Color());
            crews.DropDownItems.Add(entry);
        }
        items.Add(crews);

        var styles = new ToolStripMenuItem("格子圖示");
        foreach (var style in Enums.Styles)
        {
            var s = style;
            var entry = Item(style.Title(), () => { Settings.Shared.IconStyle = s; Saved(); app.ShowDemo(); });
            entry.Checked = Settings.Shared.IconStyle == style;
            styles.DropDownItems.Add(entry);
        }
        items.Add(styles);

        var sizes = new ToolStripMenuItem("輪盤大小");
        foreach (var size in Enums.Sizes)
        {
            var s = size;
            var entry = Item(size.Title(), () => { Settings.Shared.WheelSize = s; Saved(); app.ShowDemo(); });
            entry.Checked = Settings.Shared.WheelSize == size;
            sizes.DropDownItems.Add(entry);
        }
        items.Add(sizes);

        items.Add(Toggle("音效", Settings.Shared.Sound, () => { Settings.Shared.Sound = !Settings.Shared.Sound; Saved(); }));
        items.Add(Toggle("背景虛化", Settings.Shared.Blur, () => { Settings.Shared.Blur = !Settings.Shared.Blur; Saved(); }));
        items.Add(Toggle("完成橫幅（MISSION PASSED）", Settings.Shared.Banner, () => { Settings.Shared.Banner = !Settings.Shared.Banner; Saved(); }));
        items.Add(Toggle("登入時自動啟動", App.LaunchAtLogin, ToggleLogin));
        items.Add(new ToolStripSeparator());
        items.Add(Disabled(ToolStatus()));
        items.Add(new ToolStripSeparator());
        items.Add(Item("退出格式輪盤", app.Quit));
    }

    static void Saved() => Settings.Shared.Save();

    static void ToggleLogin()
    {
        try { App.LaunchAtLogin = !App.LaunchAtLogin; }
        catch (Exception e)
        {
            MessageBox.Show($"{e.Message}\n\n可以在「設定 → 應用程式 → 啟動」裡手動開啟格式輪盤。", "沒能設定自動啟動", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static string ToolStatus()
    {
        var ff = Shell.Has("ffmpeg") && Shell.Has("ffprobe");
        var lo = Shell.Has("soffice");
        if (ff && lo) return "彈藥充足：ffmpeg ✓  LibreOffice ✓";
        var missing = new List<string>();
        if (!ff) missing.Add("ffmpeg");
        if (!lo) missing.Add("LibreOffice");
        return "未裝備：" + string.Join("、", missing) + "（請連同 Tools 資料夾一起解壓縮）";
    }

    static void Reveal(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false }); }
        catch (Exception e) { Log.Write($"reveal failed: {e.Message}"); }
    }

    static ToolStripMenuItem Item(string title, Action action)
    {
        var entry = new ToolStripMenuItem(title);
        entry.Click += (_, _) => action();
        return entry;
    }

    static ToolStripMenuItem Toggle(string title, bool on, Action action)
    {
        var entry = Item(title, action);
        entry.Checked = on;
        return entry;
    }

    static ToolStripMenuItem Disabled(string title) => new(title) { Enabled = false };

    static Image Swatch(SKColor color)
    {
        var bmp = new Bitmap(12, 12);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));
        g.FillEllipse(brush, 1, 1, 10, 10);
        return bmp;
    }

    static Image? FileIcon(string path)
    {
        var info = new Native.SHFILEINFO();
        if (Native.SHGetFileInfo(path, 0, ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.SHFILEINFO>(), Native.SHGFI_ICON | Native.SHGFI_SMALLICON) == IntPtr.Zero
            || info.hIcon == IntPtr.Zero) return null;
        try
        {
            using var ico = Icon.FromHandle(info.hIcon);
            return ico.ToBitmap();
        }
        finally { Native.DestroyIcon(info.hIcon); }
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
    }
}
