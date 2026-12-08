using SkiaSharp;

namespace FormatWheel;

/// "MISSION PASSED" / "WASTED" splash shown after an action finishes.
public sealed class BannerView : SkView
{
    public const double BandHeight = 200;

    bool passed = true;
    string title = "", detail = "";
    /// WASTED covers the whole screen and darkens it, like GTA's death screen.
    public bool FullScreen;
    /// Intro animation, 0...1.
    public double Progress = 1;

    public void Configure(bool passed, string title, string detail)
    {
        this.passed = passed;
        this.title = title;
        this.detail = detail;
        NeedsDisplay = true;
    }

    static void Faded(SKCanvas c, double alpha)
    {
        using var p = new SKPaint { Color = SKColors.White.Alpha(alpha) };
        c.SaveLayer(p);
    }

    public override void Draw(SKCanvas c)
    {
        var ease = 1 - Math.Pow(1 - Math.Clamp(Progress, 0, 1), 3);
        if (FullScreen)
        {
            var mid = new SKPoint(Width / 2, Height / 2);
            Faded(c, ease);
            using (var shade = Radial(mid, 0, Math.Sqrt(Width * Width + Height * Height) / 2, new[] { Col.White(0.05, 0.35), Col.White(0, 0.72) }, null, extend: true))
            using (var p = new SKPaint { Shader = shade })
                c.DrawRect(0, 0, Width, Height, p);
            c.Restore();
        }
        // The band and text sit in a 200pt strip, centred (a little high on the full-screen variant).
        var b = FullScreen ? SKRect.Create(0, (float)(Height / 2 + 40 - BandHeight / 2), Width, (float)BandHeight) : SKRect.Create(0, 0, Width, Height);

        // Dark band that fades out towards both screen edges and softly at the top and bottom.
        var band = SKRect.Create(0, b.MidY - 84, b.Width, 168);
        Faded(c, ease);
        c.ClipRect(band);
        c.SaveLayer();
        using (var across = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(b.Width, 0),
                   new[] { Col.White(0, 0), Col.White(0, 0.7), Col.White(0, 0.7), Col.White(0, 0) }, new[] { 0.06f, 0.3f, 0.7f, 0.94f }, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = across })
            c.DrawRect(band, p);
        using (var down = SKShader.CreateLinearGradient(new SKPoint(0, band.Top), new SKPoint(0, band.Bottom),
                   new[] { Col.White(0, 0), Col.White(0, 1), Col.White(0, 1), Col.White(0, 0) }, new[] { 0f, 0.22f, 0.78f, 1f }, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = down, BlendMode = SKBlendMode.DstIn })
            c.DrawRect(band, p);
        c.Restore();
        c.Restore();

        // Big word, punching in from slightly larger.
        var word = passed ? "MISSION PASSED" : "WASTED";
        var color = passed ? Theme.Gold : Theme.Wasted;
        var zoom = (float)(1 + 0.22 * (1 - ease));
        Faded(c, ease);
        c.Translate(b.MidX, b.MidY + 26);
        c.Scale(zoom, zoom);
        FormatWheel.Draw.Text(c, word, new TextStyle(Fonts.Splash(passed ? 64 : 76))
        {
            Color = color, Outline = 3, OutlineColor = Col.White(0, 0.9), Shadow = 10, Kern = passed ? 2 : 4,
        }, SKPoint.Empty);
        c.Restore();

        Faded(c, ease);
        FillRect(c, SKRect.Create(b.MidX - 230, b.MidY - 14, 460, 1), Col.White(1, 0.55));
        FormatWheel.Draw.Text(c, title, new TextStyle(Fonts.Hud(21, HudWeight.Demi)) { Shadow = 4 }, new SKPoint(b.MidX, b.MidY - 33), b.Width * 0.7);
        FormatWheel.Draw.Text(c, detail, new TextStyle(Fonts.Hud(16, HudWeight.Medium)) { Color = Col.White(1, 0.78), Shadow = 3 },
            new SKPoint(b.MidX, b.MidY - 56), b.Width * 0.7);
        c.Restore();
    }
}

/// Bottom-right busy spinner, like GTA's "Saving" indicator.
public sealed class BusyView : SkView
{
    public static readonly SKSize PanelSize = new(520, 44);
    public string Text = "";
    public double Angle;

    public override void Draw(SKCanvas c)
    {
        using (var fade = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(Width, 0),
                   new[] { Col.White(0, 0), Col.White(0, 0.6) }, new[] { 0f, 0.45f }, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = fade })
            c.DrawRect(0, 0, Width, Height, p);

        var ctr = new SKPoint(Width - 26, Height / 2);
        using (var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, StrokeCap = SKStrokeCap.Round, Color = Col.White(1, 0.25) })
            c.DrawCircle(ctr, 9, ring);
        using (var arc = new SKPath())
        {
            P.Arc(arc, ctr.X, ctr.Y, 9, -Angle, -Angle + Math.PI * 1.2, clockwise: false);
            P.Stroke(c, arc, SKColors.White, 3);
        }

        var style = new TextStyle(Fonts.Hud(16, HudWeight.Demi)) { Shadow = 2, Align = TextAlign.Right };
        FormatWheel.Draw.DrawIn(c, Text, style, SKRect.Create(12, Height / 2 - 11, Width - 60, 22));
    }
}

/// Bookkeeping for the busy HUD: several jobs can run at once; the first one is shown.
public sealed class BusyJobs
{
    readonly Dictionary<Guid, (string Label, double Progress)> jobs = new();
    readonly List<Guid> order = new();
    readonly object gate = new();

    public Guid Begin(string label)
    {
        var id = Guid.NewGuid();
        lock (gate)
        {
            jobs[id] = (label, 0);
            order.Add(id);
        }
        return id;
    }

    public bool IsRunning(Guid id) { lock (gate) return jobs.ContainsKey(id); }

    public void Update(Guid id, double progress)
    {
        lock (gate) if (jobs.TryGetValue(id, out var j)) jobs[id] = (j.Label, progress);
    }

    /// Returns true when nothing is left running.
    public bool End(Guid id)
    {
        lock (gate)
        {
            jobs.Remove(id);
            order.Remove(id);
            return jobs.Count == 0;
        }
    }

    public string Text
    {
        get
        {
            lock (gate)
            {
                if (order.Count == 0) return "";
                var job = jobs[order[0]];
                var pct = job.Progress > 0.01 ? $"  {(int)(job.Progress * 100)}%" : "";
                var more = jobs.Count > 1 ? $"（還有 {jobs.Count - 1} 個）" : "";
                return $"正在處理 · {job.Label}{pct}{more}";
            }
        }
    }
}
