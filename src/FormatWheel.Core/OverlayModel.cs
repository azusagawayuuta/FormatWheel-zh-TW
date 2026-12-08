using SkiaSharp;

namespace FormatWheel;

public enum OverlayMode
{
    /// Opened by Shift during an Explorer drag; dropping picks the slot.
    Drag,
    /// Opened from the menu for chosen files; clicking picks the slot.
    Click,
    /// Opened from the menu with a sample file; nothing is converted.
    Demo,
}

/// What the platform shell provides: sound, HUD windows, and a way back onto the UI thread.
public interface IHost
{
    void Play(SfxKind kind, double after = 0);
    void BusyBegin(Guid job, string label);
    void BusyUpdate(Guid job, double progress);
    void BusyEnd(Guid job);
    /// `screen` is an opaque monitor handle the shell understands (null = the main one).
    void Banner(bool passed, string title, string detail, object? screen);
    void Evade(Wanted wanted, object? screen);
    void OnUi(Action action);
}

/// Wheel state shared by every shell: selection by direction, page flips and the per-frame animation.
/// Points are overlay-local, in points, y up (origin at the monitor's bottom-left).
public sealed class OverlayModel
{
    public readonly OverlayContent Content = new();
    public IHost? Host;

    public bool IsOpen { get; private set; }
    public OverlayMode Mode { get; private set; }
    public WheelContext? Context { get; private set; }
    public int Page { get; private set; }
    public int? Hover { get; private set; }
    public SKPoint Center { get; private set; }
    public double Radius { get; private set; } = 245;
    public Wanted Wanted { get; private set; } = new();

    SKPoint openPoint;
    bool armed;
    Guid scanToken;

    public WheelOption? CurrentOption =>
        Context != null && Hover is { } h && Page < Context.Pages.Count && h < Context.Pages[Page].Slots.Length ? Context.Pages[Page].Slots[h] : null;

    /// Lays the wheel out on a monitor of `size` points. `topInset` is the taskbar/menu band at the top.
    public void Open(WheelContext context, OverlayMode mode, SKPoint mouse, SKSize size, double topInset, double bottomInset = 0)
    {
        Context = context;
        Mode = mode;
        Page = 0;
        Hover = null;
        Radius = Math.Min(Settings.Shared.WheelSize.Radius(), (size.Height - topInset - bottomInset - 72) / 2);
        var margin = Radius + 30;
        Center = new SKPoint(
            (float)Math.Clamp(mouse.X, margin, Math.Max(margin, size.Width - margin)),
            (float)Math.Clamp(mouse.Y, bottomInset + margin, Math.Max(bottomInset + margin, size.Height - topInset - margin)));
        openPoint = mouse;
        // When the wheel had to shift away from the cursor, wait for a deliberate move before selecting.
        armed = Dist(Center, mouse) < 4;

        Content.Arrange(size, Center, Radius, topInset, context.StatLabels.Length);
        Content.SetAccent(Theme.Accent);
        Array.Clear(Content.Wheel.Glow);
        Content.Wheel.ContentFade = 1;
        Content.Wheel.Pop = 0;
        Content.Stats.Shown = context.Base.ToArray();
        Content.Apply(context, Page, null);
        Content.Dim.NeedsDisplay = true;
        Wanted = new Wanted();
        Content.Wanted.Reset();
        IsOpen = true;
        Log.Write($"wheel: open {mode} kind={context.Kind} files={context.Files.Count} center={(int)Center.X},{(int)Center.Y} mouse={(int)mouse.X},{(int)mouse.Y}");
        Host?.Play(SfxKind.Open);

        if (mode == OverlayMode.Demo)
        {
            Reveal(new Wanted(3, new[] { "GPS 定位", "iPhone 15 Pro", "拍攝時間" }));
        }
        else
        {
            var token = Guid.NewGuid();
            scanToken = token;
            var files = context.Files.ToList();
            Task.Run(async () =>
            {
                var found = await Privacy.Scan(files);
                Host?.OnUi(() =>
                {
                    if (IsOpen && scanToken == token) Reveal(found);
                });
            });
        }
    }

    void Reveal(Wanted found)
    {
        Wanted = found;
        Content.Wanted.Show(found);
        if (found.Level > 0)
        {
            Host?.Play(SfxKind.Wanted);
            Log.Write($"wheel: wanted level {found.Level} ({string.Join(", ", found.Reasons)})");
        }
    }

    public void MarkClosed()
    {
        if (IsOpen) Log.Write("wheel: close");
        IsOpen = false;
    }

    static double Dist(SKPoint a, SKPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // MARK: - Selection

    int? SlotAt(SKPoint p)
    {
        if (!armed)
        {
            if (Dist(p, openPoint) <= 12) return null;
            armed = true;
        }
        double dx = p.X - Center.X, dy = p.Y - Center.Y;
        var deadZone = Math.Max(28, Radius * 0.6 * 0.3);
        if (Math.Sqrt(dx * dx + dy * dy) < deadZone) return null;
        var theta = Math.Atan2(dx, dy);
        if (theta < 0) theta += 2 * Math.PI;
        var index = (int)((theta + Math.PI / 8) / (Math.PI / 4)) % 8;
        // A little hysteresis so the highlight doesn't flicker on a boundary.
        if (Hover is { } current && current != index)
        {
            var diff = Math.Abs(theta - current * Math.PI / 4);
            if (diff > Math.PI) diff = 2 * Math.PI - diff;
            if (diff < Math.PI / 8 + 0.07) index = current;
        }
        return index;
    }

    public void UpdateHover(SKPoint p)
    {
        if (Context == null) return;
        var next = SlotAt(p);
        if (next == Hover) return;
        Hover = next;
        Content.Apply(Context, Page, Hover);
        if (CurrentOption != null) Host?.Play(SfxKind.Tick);
    }

    public void FlipPage()
    {
        if (!IsOpen || Context == null || Context.Pages.Count <= 1) return;
        Page = (Page + 1) % Context.Pages.Count;
        Content.Wheel.ContentFade = 0.1;
        Content.Apply(Context, Page, Hover);
        Host?.Play(SfxKind.Page);
    }

    // MARK: - Animation tick

    /// One frame. Marks the panels that changed with NeedsDisplay.
    public void Tick(double dt, SKPoint mouse)
    {
        if (!IsOpen || Context == null) return;
        dt = Math.Min(0.05, dt);
        UpdateHover(mouse);

        var wheel = Content.Wheel;
        var dirty = false;
        var slots = Page < Context.Pages.Count ? Context.Pages[Page].Slots : Array.Empty<WheelOption?>();
        for (int i = 0; i < 8; i++)
        {
            double target = 0;
            if (i == Hover && i < slots.Length && slots[i] is { } option) target = option.Enabled ? 1 : 0.35;
            var g = wheel.Glow[i];
            if (g == target) continue;
            wheel.Glow[i] = Math.Abs(target - g) < 0.004 ? target : g + (target - g) * Math.Min(1, dt * 24);
            dirty = true;
        }
        if (wheel.ContentFade < 1)
        {
            wheel.ContentFade = Math.Min(1, wheel.ContentFade + dt * 7);
            dirty = true;
        }
        if (wheel.Pop < 1)
        {
            wheel.Pop = Math.Min(1, wheel.Pop + dt / 0.16);
            dirty = true;
        }
        if (dirty) wheel.NeedsDisplay = true;

        var stats = Content.Stats;
        var statsDirty = false;
        if (stats.Shown.Length < stats.Target.Length) Array.Resize(ref stats.Shown, stats.Target.Length);
        for (int i = 0; i < stats.Target.Length; i++)
        {
            double current = stats.Shown[i], target = stats.Target[i];
            if (current == target) continue;
            stats.Shown[i] = Math.Abs(target - current) < 0.002 ? target : current + (target - current) * Math.Min(1, dt * 14);
            statsDirty = true;
        }
        if (statsDirty) stats.NeedsDisplay = true;

        var stars = Content.Wanted;
        if (stars.Level > 0)
        {
            stars.Phase += dt;
            if (stars.Appear < 1) stars.Appear = Math.Min(1, stars.Appear + dt / 0.9);
            // Pointing at 去隱私 previews losing the cops: the stars start to blink.
            var lyingLow = CurrentOption is { Enabled: true } o && o.Id.EndsWith(".strip");
            stars.Evading = lyingLow;
            stars.Caption = lyingLow ? "鬆手 = 甩掉警察" : null;
            stars.NeedsDisplay = true;
        }
    }
}

/// Runs a chosen slot in the background and reports back with the HUD and banner.
public static class Runner
{
    public static void Run(IHost host, WheelOption option, IReadOnlyList<string> files, object? screen, Wanted? wanted = null)
    {
        wanted ??= new Wanted();
        var name = files.Count == 1 ? Path.GetFileName(files[0].TrimEnd('\\', '/')) : $"{files.Count} 個檔案";
        var job = Guid.NewGuid();
        host.BusyBegin(job, $"{name} → {option.Title}");
        string id = option.Id, label = option.Title;
        Log.Write($"run: {id} on {files.Count} file(s)");
        Task.Run(async () =>
        {
            try
            {
                var summary = await Engine.Run(id, label, files, p => host.OnUi(() => host.BusyUpdate(job, p)));
                Log.Write($"run: ok → {string.Join(", ", summary.Outputs)} {summary.Detail}");
                host.OnUi(() =>
                {
                    host.BusyEnd(job);
                    Recents.Add(summary.Outputs);
                    var detail = summary.Detail;
                    var evaded = id.EndsWith(".strip") && wanted.Level > 0;
                    // The chosen weapon is racked first, then the mission-passed sting.
                    host.Play(Weapons.Of(id).Sound());
                    host.Play(evaded ? SfxKind.Evaded : SfxKind.Passed, 0.3);
                    if (evaded)
                    {
                        host.Evade(wanted, screen);
                        detail = "通緝 " + new string('★', wanted.Level) + " 已解除" + (summary.Saved != null ? $" · 存到「{summary.Saved}」" : "");
                    }
                    host.Banner(true, summary.Title, detail, screen);
                });
            }
            catch (Exception e)
            {
                var message = Engine.Friendly(e).Message;
                Log.Write($"run: failed {id}: {e}");
                host.OnUi(() =>
                {
                    host.BusyEnd(job);
                    host.Play(SfxKind.Wasted);
                    host.Banner(false, $"{name}  →  {label}", message, screen);
                });
            }
        });
    }

    /// Demo wheel: nothing is converted, it only plays the finish.
    public static void Demo(IHost host, WheelOption option, WheelContext context, object? screen)
    {
        host.Play(Weapons.Of(option.Id).Sound());
        host.Play(SfxKind.Passed, 0.3);
        host.Banner(true, $"{context.Headline}  →  {option.Title}", "演示模式 · 拖一個真檔案再按 ⇧ 試試", screen);
    }
}
