using SkiaSharp;

namespace FormatWheel;

/// A drawable panel. `Frame` is in the overlay's points (y up, origin bottom-left);
/// `Draw` gets a canvas whose origin is the panel's bottom-left corner, y up.
public abstract class SkView
{
    public SKRect Frame { get; set; }
    public bool Hidden { get; set; }
    /// Set when the content changed and the host should repaint this panel.
    public bool NeedsDisplay { get; set; } = true;
    public float Width => Frame.Width;
    public float Height => Frame.Height;
    public abstract void Draw(SKCanvas c);

    /// A rect given in a top-left (flipped) system, converted to this view's y-up space.
    protected SKRect Flip(double x, double y, double w, double h) => SKRect.Create((float)x, (float)(Height - y - h), (float)w, (float)h);

    protected static void FillRect(SKCanvas c, SKRect r, SKColor color)
    {
        using var p = new SKPaint { Color = color };
        c.DrawRect(r, p);
    }

    protected static SKShader Radial(SKPoint center, double r0, double r1, SKColor[] colors, float[]? stops, bool extend = false) =>
        r0 <= 0
            ? SKShader.CreateRadialGradient(center, (float)r1, colors, stops, extend ? SKShaderTileMode.Clamp : SKShaderTileMode.Decal)
            : SKShader.CreateTwoPointConicalGradient(center, (float)r0, center, (float)r1, colors, stops, extend ? SKShaderTileMode.Clamp : SKShaderTileMode.Decal);
}

/// The weapon wheel itself: eight ring slots, dividers, highlight and the hub read-out.
public sealed class WheelView : SkView
{
    public WheelContext? Context;
    public int Page;
    public int? Hover;
    /// Animated highlight amount per slot (0...1).
    public double[] Glow = new double[8];
    public double Radius = 245;
    /// Fades slot contents in after a page flip.
    public double ContentFade = 1;
    /// Open animation, 0...1: the wheel grows into place.
    public double Pop = 1;
    public SKColor Accent = Theme.Accent;

    public double Inner => Radius * 0.56;
    SKPoint HubPt => new(Width / 2, Height / 2);
    double Scale => Radius / 245;
    const double Step = Math.PI / 4;

    public static double Side(double radius) => (radius + 36) * 2;

    public override void Draw(SKCanvas c)
    {
        if (Context == null || Context.Pages.Count == 0) return;
        var pageIndex = Math.Clamp(Page, 0, Context.Pages.Count - 1);
        var page = Context.Pages[pageIndex];
        var m = c.TotalMatrix;
        var d = (float)Math.Sqrt(m.ScaleX * m.ScaleX + m.SkewY * m.SkewY);
        Prepare(page, pageIndex, d);

        var eased = 1 - Math.Pow(1 - Math.Clamp(Pop, 0, 1), 3);
        var k = (float)(0.9 + 0.1 * eased);
        c.Save();
        c.Translate(Width / 2, Height / 2);
        c.Scale(k, k);
        c.Translate(-Width / 2, -Height / 2);
        // The static parts (shadows, text with drop shadows) are baked into images once per page;
        // drawing them every frame on the CPU took ~75 ms and made the wheel stutter on Windows.
        var all = SKRect.Create(0, 0, (float)Width, (float)Height);
        Blit(c, baseImage!, all);
        DrawGlow(c);
        Blit(c, linesImage!, all);
        Blit(c, slotsImage!, all, ContentFade);
        var hubKey = $"{Hover?.ToString() ?? "-"}";
        if (!hubImages.TryGetValue(hubKey, out var hub))
        {
            if (hubImages.Count > 24) ClearHubs();
            hub = hubImages[hubKey] = Bake(d, HubArea, x => DrawHub(x, Context, page));
        }
        Blit(c, hub, HubArea);
        c.Restore();
    }

    // MARK: - Layer cache

    SKImage? baseImage, linesImage, slotsImage;
    readonly Dictionary<string, SKImage> hubImages = new();
    string? cacheKey;
    WheelContext? cachedContext;

    SKRect HubArea
    {
        get
        {
            var half = (float)(Inner * 1.02);
            return SKRect.Create((float)(Width / 2 - half), (float)(Height / 2 - half), half * 2, half * 2);
        }
    }

    /// Bakes the static layers ahead of the first frame (d = device pixels per point), so opening doesn't hitch.
    public void Warm(double d)
    {
        if (Context == null || Context.Pages.Count == 0) return;
        var pageIndex = Math.Clamp(Page, 0, Context.Pages.Count - 1);
        Prepare(Context.Pages[pageIndex], pageIndex, (float)d);
    }

    void Prepare(WheelPage page, int pageIndex, float d)
    {
        var key = $"{pageIndex}|{Width}|{Height}|{Radius}|{Accent}|{Settings.Shared.IconStyle}|{d:F3}";
        if (key == cacheKey && ReferenceEquals(cachedContext, Context) && baseImage != null) return;
        cacheKey = key;
        cachedContext = Context;
        baseImage?.Dispose();
        linesImage?.Dispose();
        slotsImage?.Dispose();
        ClearHubs();
        var all = SKRect.Create(0, 0, (float)Width, (float)Height);
        baseImage = Bake(d, all, DrawRingBase);
        linesImage = Bake(d, all, DrawRingLines);
        slotsImage = Bake(d, all, x => DrawSlots(x, page, 1));
    }

    void ClearHubs()
    {
        foreach (var image in hubImages.Values) image.Dispose();
        hubImages.Clear();
    }

    /// Renders `draw` (in this view's y-up points) into an image at `d` device pixels per point, covering `area`.
    static SKImage Bake(float d, SKRect area, Action<SKCanvas> draw)
    {
        var w = Math.Max(1, (int)Math.Ceiling(area.Width * d));
        var h = Math.Max(1, (int)Math.Ceiling(area.Height * d));
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        c.Scale(d);
        c.Translate(-area.Left, area.Bottom);
        c.Scale(1, -1);
        draw(c);
        return surface.Snapshot();
    }

    static void Blit(SKCanvas c, SKImage image, SKRect area, double alpha = 1)
    {
        if (alpha <= 0.002) return;
        c.Save();
        c.Translate(area.Left, area.Bottom);
        c.Scale(1, -1);
        using var paint = new SKPaint { Color = SKColors.White.Alpha(Math.Min(1, alpha)) };
        c.DrawImage(image, SKRect.Create(0, 0, area.Width, area.Height), new SKSamplingOptions(SKFilterMode.Linear), paint);
        c.Restore();
    }

    void DrawRingBase(SKCanvas c)
    {
        var ctr = HubPt;
        double R = Radius, r = Inner;

        // Hub shading keeps the read-out legible on bright wallpapers.
        using (var hubShade = Radial(ctr, 0, r, new[] { Col.White(0, 0.42), Col.White(0, 0) }, null))
        using (var paint = new SKPaint { Shader = hubShade, IsAntialias = true })
            c.DrawCircle(ctr, (float)r, paint);

        // Ring body with a soft shadow so it floats above the blurred desktop.
        using (var ring = new SKPath { FillType = SKPathFillType.EvenOdd })
        {
            ring.AddCircle(ctr.X, ctr.Y, (float)R);
            ring.AddCircle(ctr.X, ctr.Y, (float)r);
            c.Save();
            P.ShadowLayer(c, -4 * Scale, 28 * Scale, Col.White(0, 0.5));
            P.Fill(c, ring, Col.White(0.14, 0.52));
            c.Restore();
            c.Restore();
        }

        for (int i = 0; i < 8; i++)
        {
            var t = i * Step;
            using var sector = Geo.Sector(ctr, r, R, t - Step / 2, t + Step / 2);
            c.Save();
            c.ClipPath(sector, antialias: true);
            using (var lift = Radial(ctr, r, R, new[] { Col.White(1, 0.07), Col.White(1, 0.17) }, null))
            using (var paint = new SKPaint { Shader = lift })
                c.DrawCircle(ctr, (float)R + 1, paint);
            c.Restore();
        }
    }

    /// The parts that animate on hover: each sector's highlight and the thick rim arc under it.
    void DrawGlow(SKCanvas c)
    {
        var ctr = HubPt;
        double R = Radius, r = Inner;
        var light = Accent.Mixed(SKColors.White, 0.72);
        for (int i = 0; i < 8; i++)
        {
            var h = Glow[i];
            if (h <= 0.002) continue;
            var t = i * Step;
            using var sector = Geo.Sector(ctr, r, R, t - Step / 2, t + Step / 2);
            c.Save();
            c.ClipPath(sector, antialias: true);
            using var lit = Radial(ctr, r, R, new[]
            {
                light.Alpha(0.46 * h), Accent.Mixed(SKColors.White, 0.3).Alpha(0.6 * h), Accent.Alpha(0.95 * h),
            }, new[] { 0f, 0.55f, 1f });
            using var paint = new SKPaint { Shader = lit };
            c.DrawCircle(ctr, (float)R + 1, paint);
            c.Restore();
        }

        // The thick rim arc under the selected slot.
        var rim = Math.Max(4, 7 * Scale);
        for (int i = 0; i < 8; i++)
        {
            if (Glow[i] <= 0.002) continue;
            var t = i * Step;
            using var arc = Geo.Arc(ctr, R - rim / 2, t - Step / 2 + 0.003, t + Step / 2 - 0.003);
            P.Stroke(c, arc, Accent.Alpha(Glow[i]), rim, SKStrokeCap.Butt, SKStrokeJoin.Miter);
        }
    }

    void DrawRingLines(SKCanvas c)
    {
        var ctr = HubPt;
        double R = Radius, r = Inner;
        // Thin white dividers, plus faint inner and outer edges.
        using (var dividers = new SKPath())
        {
            for (int i = 0; i < 8; i++)
            {
                var t = i * Step + Step / 2;
                dividers.MoveTo(Geo.Point(ctr, r, t));
                dividers.LineTo(Geo.Point(ctr, R, t));
            }
            P.Stroke(c, dividers, Col.White(1, 0.8), Math.Max(1.2, 1.7 * Scale), SKStrokeCap.Butt, SKStrokeJoin.Miter);
        }
        // Dark outer rim and a lighter inner one, as on the in-game wheel.
        var outerRim = Math.Max(2.5, 4 * Scale);
        Circle(c, ctr, R - outerRim / 2, Col.White(0, 0.6), outerRim);
        Circle(c, ctr, r, Col.White(0, 0.45), Math.Max(1.5, 2.4 * Scale));
        Circle(c, ctr, R - outerRim - 0.5, Col.White(1, 0.16), 1);
    }

    static void Circle(SKCanvas c, SKPoint ctr, double radius, SKColor color, double width)
    {
        using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = color, StrokeWidth = (float)width };
        c.DrawCircle(ctr, (float)radius, p);
    }

    void DrawSlots(SKCanvas c, WheelPage page, double fade)
    {
        var ctr = HubPt;
        var s = Scale;
        var mid = (Inner + Radius) / 2;
        for (int i = 0; i < 8; i++)
        {
            var option = i < page.Slots.Length ? page.Slots[i] : null;
            if (option == null) continue;
            var p = Geo.Point(ctr, mid, i * Step);
            // The source's own format stays readable ("當前"); missing tools fade further.
            var isCurrent = option.Ammo == "當前";
            var alpha = (option.Enabled ? 1 : (isCurrent ? 0.72 : 0.38)) * fade;
            // A faded slot draws through a layer bounded to the slot; a fully opaque one needs none.
            var cell = (float)(80 * s);
            if (alpha < 0.999)
                using (var layer = new SKPaint { Color = SKColors.White.Alpha(alpha) })
                    c.SaveLayer(SKRect.Create(p.X - cell, p.Y - cell, cell * 2, cell * 2), layer);
            else c.Save();
            if (Settings.Shared.IconStyle == IconStyle.Weapons)
            {
                // GTA layout: the weapon silhouette, with the format name underneath where the ammo count sits.
                // Side slots only have the ring's thickness to spare, top and bottom have the full chord.
                var across = Math.Abs(Math.Sin(i * Step));
                var width = (128 - 30 * across) * s;
                var box = SKRect.Create((float)(p.X - width / 2), (float)(p.Y - 9 * s), (float)width, (float)(45 * s));
                Weapons.Of(option.Id).Draw(c, box, 1.9 * s);
                var name = option.Big ?? option.Ammo;
                var label = option.Enabled ? name : (option.Big != null ? $"{option.Big} · {option.Ammo}" : option.Ammo);
                FormatWheel.Draw.Text(c, label, new TextStyle(Fonts.Badge((option.Enabled ? 19 : 15) * s)) { Outline = 1.8 * s, Shadow = 3, Kern = 0.4 },
                    P.Pt(p.X, p.Y - 27 * s));
            }
            else
            {
                // Icon that shows what the format is, its name, and the one-word trait under it.
                Glyph.Of(option.Id).Draw(c, SKRect.Create((float)(p.X - 29 * s), (float)(p.Y - 2 * s), (float)(58 * s), (float)(58 * s)));
                var name = option.Big ?? option.Title;
                FormatWheel.Draw.Text(c, name, new TextStyle(Fonts.Badge((name.Length > 4 ? 19 : 23) * s)) { Outline = 2 * s, Shadow = 4, Kern = 0.4 },
                    P.Pt(p.X, p.Y - 16 * s));
                if (option.Big != null || !option.Enabled)
                    FormatWheel.Draw.Text(c, option.Ammo, new TextStyle(Fonts.Hud(13 * s, HudWeight.Bold)) { Outline = 1.4 * s, OutlineColor = Col.White(0, 0.7), Shadow = 2 },
                        P.Pt(p.X, p.Y - 35 * s));
            }
            c.Restore();
        }
    }

    void DrawHub(SKCanvas c, WheelContext context, WheelPage page)
    {
        var ctr = HubPt;
        double r = Inner, s = Scale;
        var option = Hover is { } h && h < page.Slots.Length ? page.Slots[h] : null;

        // Like GTA's hub naming the highlighted weapon; otherwise which wheel this is.
        var kicker = option != null && Settings.Shared.IconStyle == IconStyle.Weapons
            ? Weapons.Of(option.Id).Title()
            : $"{context.Kind.Title()} · {page.Name}";
        FormatWheel.Draw.Text(c, kicker, new TextStyle(Fonts.Hud(15 * s, HudWeight.Bold)) { Color = Col.White(1, 0.9), Shadow = 3, Kern = 1.2 },
            P.Pt(ctr.X, ctr.Y + r * 0.5), r * 1.5);

        var title = option?.Title ?? context.Headline;
        double titleSize = option == null ? 23 : 30;
        FormatWheel.Draw.Text(c, title, new TextStyle(Fonts.Hud(titleSize * s, HudWeight.Bold)) { Outline = 1.4 * s, OutlineColor = Col.White(0, 0.5), Shadow = 6 },
            P.Pt(ctr.X, ctr.Y + r * 0.21), r * 1.62);

        var detail = context.Summary;
        var color = Col.White(1, 0.86);
        if (option != null)
        {
            if (option.Enabled) detail = option.Detail;
            else
            {
                detail = option.Note ?? "現在用不了";
                color = Theme.Loss.Mixed(SKColors.White, 0.45);
            }
        }
        FormatWheel.Draw.Text(c, detail, new TextStyle(Fonts.Hud(14.5 * s, HudWeight.Medium)) { Color = color, Shadow = 3, Wraps = true },
            P.Pt(ctr.X, ctr.Y - r * 0.13), r * 1.42);

        if (context.Pages.Count > 1) DrawPager(c, context.Pages.Count, P.Pt(ctr.X, ctr.Y - r * 0.5));
    }

    void DrawPager(SKCanvas c, int count, SKPoint p)
    {
        var s = Scale;
        var label = $"{Page + 1} / {count}";
        var style = new TextStyle(Fonts.Hud(18 * s, HudWeight.Demi)) { Shadow = 3 };
        var width = FormatWheel.Draw.Size(label, style).Width;
        FormatWheel.Draw.Text(c, label, style, p);
        var gap = width / 2 + 15 * s;
        Chevron(c, P.Pt(p.X - gap, p.Y), -1, s);
        Chevron(c, P.Pt(p.X + gap, p.Y), 1, s);
    }

    /// Stand-in for the SF Symbols "chevron.left/right" at 15 pt, black weight.
    void Chevron(SKCanvas c, SKPoint at, int dir, double s)
    {
        double w = 5.4 * s, h = 6.2 * s;
        using var path = new SKPath();
        path.MoveTo((float)(at.X - dir * w / 2), (float)(at.Y + h));
        path.LineTo((float)(at.X + dir * w / 2), at.Y);
        path.LineTo((float)(at.X - dir * w / 2), (float)(at.Y - h));
        P.Stroke(c, path, Accent, 3.9 * s);
    }
}

/// Top-right stat panel. Bars compare the dragged file with the highlighted result:
/// white is what stays, blue is an upgrade, red is what you give up.
public sealed class StatsPanelView : SkView
{
    public string Title = "";
    public string Caption = "";
    public IReadOnlyList<string> Labels = Array.Empty<string>();
    public double[] Base = Array.Empty<double>();
    public double[] Target = Array.Empty<double>();
    public double[] Shown = Array.Empty<double>();
    public SKColor Accent = Theme.Accent;

    public const double PanelWidth = 316;
    public static double PanelHeight(int rows) => 72 + rows * 27 + 12;

    public override void Draw(SKCanvas c)
    {
        FillRect(c, SKRect.Create(0, 0, Width, Height), Col.White(0, 0.7));
        FillRect(c, Flip(0, 0, Width, 3), Accent);

        FormatWheel.Draw.DrawIn(c, Title, new TextStyle(Fonts.Hud(20, HudWeight.Bold)) { Shadow = 0, Align = TextAlign.Left }, Flip(16, 12, Width - 32, 28));
        FormatWheel.Draw.DrawIn(c, Caption, new TextStyle(Fonts.Hud(13, HudWeight.Medium)) { Color = Col.White(1, 0.62), Shadow = 0, Align = TextAlign.Left },
            Flip(16, 40, Width - 32, 20));
        FillRect(c, Flip(16, 62, Width - 32, 1), Col.White(1, 0.12));

        for (int i = 0; i < Labels.Count; i++)
        {
            double y = 72 + i * 27;
            FormatWheel.Draw.DrawIn(c, Labels[i], new TextStyle(Fonts.Hud(14, HudWeight.Demi)) { Color = Col.White(1, 0.92), Shadow = 0, Align = TextAlign.Left },
                Flip(16, y, 84, 20));
            var start = i < Base.Length ? Base[i] : 0;
            DrawBar(c, 104, y + 6, Width - 120, 8, start, i < Shown.Length ? Shown[i] : start);
        }
    }

    void DrawBar(SKCanvas c, double x, double y, double w, double h, double baseV, double value)
    {
        FillRect(c, Flip(x, y, w, h), Col.White(1, 0.17));
        double lo = Math.Min(baseV, value), hi = Math.Max(baseV, value);
        FillRect(c, Flip(x, y, w * lo, h), Col.White(0.96));
        if (hi - lo > 0.004) FillRect(c, Flip(x + w * lo, y, w * (hi - lo), h), value > baseV ? Theme.Gain : Theme.Loss);
        for (int k = 1; k < 5; k++) FillRect(c, Flip(x + w * k / 5 - 1, y, 2, h), Col.White(0, 0.75));
    }
}

/// Top-left help box, in the style of GTA's "Press ~INPUT~ to …" prompts.
public sealed class HelpPanelView : SkView
{
    public readonly record struct Piece(string Text, bool Key);

    public List<Piece[]> Lines = new()
    {
        new[] { new Piece("按", false), new Piece("⇧ Shift", true), new Piece("切換  轉換 / 工具", false) },
        new[] { new Piece("朝格子方向拖，", false), new Piece("鬆開滑鼠", true), new Piece("執行", false) },
        new[] { new Piece("移回中心再鬆開 = 取消", false) },
    };

    public static readonly SKSize PanelSize = new(286, 104);
    public SKColor Accent = Theme.Accent;

    public override void Draw(SKCanvas c)
    {
        FillRect(c, SKRect.Create(0, 0, Width, Height), Col.White(0, 0.74));
        FillRect(c, Flip(0, 0, Width, 3), Accent);
        var textStyle = new TextStyle(Fonts.Hud(15, HudWeight.Demi)) { Shadow = 0, Align = TextAlign.Left };
        for (int i = 0; i < Lines.Count; i++)
        {
            double x = 14;
            double y = 16 + i * 28;
            foreach (var piece in Lines[i])
            {
                if (!piece.Key)
                {
                    var w = FormatWheel.Draw.Size(piece.Text, textStyle).Width;
                    FormatWheel.Draw.DrawIn(c, piece.Text, textStyle, Flip(x, y + 1, w + 2, 22));
                    x += w + 4;
                }
                else x += DrawKey(c, piece.Text, x, y + 1) + 4;
            }
        }
    }

    double DrawKey(SKCanvas c, string key, double x, double y)
    {
        var style = new TextStyle(Fonts.Hud(13, HudWeight.Bold)) { Color = SKColors.Black, Shadow = 0 };
        var w = Math.Max(22, FormatWheel.Draw.Size(key, style).Width + 12);
        var r = Flip(x, y, w, 21);
        using (var p = new SKPaint { Color = Col.White(0.95), IsAntialias = true })
            c.DrawRoundRect(r, 4, 4, p);
        FormatWheel.Draw.Text(c, key, style, new SKPoint(r.MidX, r.MidY));
        return w;
    }
}

/// Darkens the desktop with a vignette centred on the wheel, like GTA's slow-mo screen.
public sealed class DimView : SkView
{
    public SKPoint Focus;

    public override void Draw(SKCanvas c)
    {
        FillRect(c, SKRect.Create(0, 0, Width, Height), Col.White(0, 0.26));
        var reach = Math.Sqrt(Width * Width + Height * Height) * 0.7;
        using var shader = Radial(Focus, 0, reach, new[] { Col.White(0, 0), Col.White(0, 0), Col.White(0, 0.5) }, new[] { 0f, 0.15f, 1f }, extend: true);
        using var p = new SKPaint { Shader = shader };
        c.DrawRect(SKRect.Create(0, 0, Width, Height), p);
    }
}

/// GTA wanted level, top right: five stars, earned ones lit, red/blue police flash behind them.
public sealed class WantedView : SkView
{
    public static readonly SKSize PanelSize = new(380, 70);

    public int Level { get; private set; }
    IReadOnlyList<string> reasons = Array.Empty<string>();
    /// 0...1 while the stars light up one by one.
    public double Appear = 1;
    /// Seconds since shown; drives the police flash and the blink.
    public double Phase;
    /// Losing the cops: earned stars blink between white and grey.
    public bool Evading;
    public string? Caption;

    public void Show(Wanted wanted)
    {
        Level = wanted.Level;
        reasons = wanted.Reasons;
        Appear = 0;
        Phase = 0;
        Evading = false;
        Caption = null;
        Hidden = Level == 0;
        NeedsDisplay = true;
    }

    public void Reset() => Show(new Wanted());

    public override void Draw(SKCanvas c)
    {
        if (Level <= 0) return;
        const double radius = 15, gap = 5;
        var rowWidth = radius * 2 * 5 + gap * 4;
        var rowMid = P.Pt(Width - rowWidth / 2 - 4, Height - radius - 6);

        // Police lights behind the stars while wanted.
        if (!Evading)
        {
            var red = (int)(Phase * 4) % 2 == 0;
            var light = red ? Col.Rgb(0.95, 0.15, 0.18, 0.5) : Col.Rgb(0.15, 0.4, 1, 0.5);
            c.Save();
            c.Translate(rowMid.X, rowMid.Y);
            c.Scale(2.6f, 1);
            using (var glow = Radial(SKPoint.Empty, 0, rowWidth * 0.36, new[] { light, light.Alpha(0) }, null))
            using (var p = new SKPaint { Shader = glow })
                c.DrawCircle(0, 0, (float)(rowWidth * 0.36), p);
            c.Restore();
        }

        for (int i = 0; i < 5; i++)
        {
            // Stars fill right-to-left like GTA: the leftmost slot is the fifth star.
            var rank = 4 - i;
            var center = P.Pt(rowMid.X - rowWidth / 2 + radius + i * (radius * 2 + gap), rowMid.Y);
            var earned = rank < Level;
            var start = rank * 0.16;
            var local = earned ? Math.Clamp((Appear - start) / 0.3, 0, 1) : 1;
            var pop = earned ? 1 + 0.45 * Math.Sin(local * Math.PI) * (1 - local) : 1;
            using var path = Star(center, radius * pop, radius * pop * 0.47);
            if (earned && local > 0)
            {
                var lit = !Evading || (int)(Phase * 7) % 2 == 0;
                c.Save();
                P.ShadowLayer(c, -1, 4, Col.White(0, 0.7));
                P.Fill(c, path, lit ? SKColors.White : Col.White(0.55, 0.9));
                c.Restore();
                c.Restore();
                P.Stroke(c, path, Col.White(0, 0.85), 1.6, SKStrokeCap.Butt, SKStrokeJoin.Round);
            }
            else
            {
                P.Fill(c, path, Col.White(0, 0.38));
                P.Stroke(c, path, Col.White(1, 0.28), 1, SKStrokeCap.Butt, SKStrokeJoin.Miter);
            }
        }

        var text = Caption ?? string.Join(" · ", reasons.Take(3));
        if (text.Length == 0) return;
        var style = new TextStyle(Fonts.Hud(13, HudWeight.Demi)) { Color = Col.White(1, 0.92), Shadow = 0, Align = TextAlign.Right };
        var width = Math.Min(FormatWheel.Draw.Size(text, style).Width + 18, Width);
        var pill = SKRect.Create((float)(Width - width), 2, (float)width, 20);
        using (var p = new SKPaint { Color = Col.White(0, 0.62), IsAntialias = true })
            c.DrawRoundRect(pill, 3, 3, p);
        var inset = pill;
        inset.Inflate(-9, -1.5f);
        FormatWheel.Draw.DrawIn(c, text, style, inset);
    }

    public static SKPath Star(SKPoint center, double outer, double inner)
    {
        var path = new SKPath();
        for (int k = 0; k < 10; k++)
        {
            var r = k % 2 == 0 ? outer : inner;
            var a = k * Math.PI / 5;
            var p = P.Pt(center.X + Math.Sin(a) * r, center.Y + Math.Cos(a) * r);
            if (k == 0) path.MoveTo(p); else path.LineTo(p);
        }
        path.Close();
        return path;
    }
}

/// Everything drawn on top of the (blurred) desktop. Shared by the live overlay and snapshots.
public sealed class OverlayContent
{
    public readonly DimView Dim = new();
    public readonly WheelView Wheel = new();
    public readonly StatsPanelView Stats = new();
    public readonly HelpPanelView Help = new();
    public readonly WantedView Wanted = new();
    public SKSize Size;

    public IEnumerable<SkView> Views => new SkView[] { Dim, Wheel, Stats, Help, Wanted };

    public void Arrange(SKSize size, SKPoint wheelCenter, double radius, double topInset, int rows)
    {
        Size = size;
        Dim.Frame = SKRect.Create(0, 0, size.Width, size.Height);
        Dim.Focus = wheelCenter;
        var side = WheelView.Side(radius);
        Wheel.Radius = radius;
        Wheel.Frame = SKRect.Create((float)(wheelCenter.X - side / 2), (float)(wheelCenter.Y - side / 2), (float)side, (float)side);

        const double margin = 28;
        var statsHeight = StatsPanelView.PanelHeight(rows);
        var stars = WantedView.PanelSize;
        // Top-right stack: the stat panel, with the wanted stars hanging underneath it.
        var statsFrame = SKRect.Create((float)(size.Width - StatsPanelView.PanelWidth - margin), (float)(size.Height - topInset - margin - statsHeight),
            (float)StatsPanelView.PanelWidth, (float)statsHeight);
        var starsFrame = SKRect.Create((float)(size.Width - stars.Width - margin), (float)(statsFrame.Top - 8 - stars.Height), stars.Width, stars.Height);
        var helpFrame = SKRect.Create((float)margin, (float)(size.Height - topInset - margin - HelpPanelView.PanelSize.Height),
            HelpPanelView.PanelSize.Width, HelpPanelView.PanelSize.Height);
        var ringRect = SKRect.Create((float)(wheelCenter.X - radius), (float)(wheelCenter.Y - radius), (float)(radius * 2), (float)(radius * 2));
        if (statsFrame.IntersectsWith(ringRect) || starsFrame.IntersectsWith(ringRect))
        {
            starsFrame.Location = new SKPoint(starsFrame.Left, (float)margin);
            statsFrame.Location = new SKPoint(statsFrame.Left, starsFrame.Bottom + 8);
        }
        if (helpFrame.IntersectsWith(ringRect)) helpFrame.Location = new SKPoint(helpFrame.Left, (float)margin);
        Stats.Frame = statsFrame;
        Help.Frame = helpFrame;
        Wanted.Frame = starsFrame;
    }

    public void Apply(WheelContext context, int page, int? hover)
    {
        Wheel.Context = context;
        Wheel.Page = page;
        Wheel.Hover = hover;
        var slots = page < context.Pages.Count ? context.Pages[page].Slots : Array.Empty<WheelOption?>();
        var option = hover is { } h && h < slots.Length ? slots[h] : null;
        Stats.Labels = context.StatLabels;
        Stats.Base = context.Base;
        if (option != null)
        {
            Stats.Title = option.Title;
            Stats.Caption = option.Enabled ? $"{context.Headline}  →  {option.Title}" : (option.Note ?? "");
            Stats.Target = option.Enabled ? (option.Stats ?? context.Base) : context.Base;
        }
        else
        {
            Stats.Title = context.Headline;
            Stats.Caption = context.Summary;
            Stats.Target = context.Base;
        }
        if (Stats.Shown.Length != Stats.Target.Length) Stats.Shown = context.Base.ToArray();
        Stats.Hidden = context.StatLabels.Length == 0;
        Wheel.NeedsDisplay = true;
        Stats.NeedsDisplay = true;
    }

    public void SetAccent(SKColor color)
    {
        Wheel.Accent = color;
        Stats.Accent = color;
        Help.Accent = color;
    }

    /// Paints every visible panel into one canvas (y up, overlay points) — used by snapshots.
    public void DrawAll(SKCanvas c)
    {
        foreach (var v in Views)
        {
            if (v.Hidden) continue;
            c.Save();
            c.Translate(v.Frame.Left, v.Frame.Top);
            c.ClipRect(SKRect.Create(0, 0, v.Width, v.Height));
            v.Draw(c);
            c.Restore();
        }
    }
}
