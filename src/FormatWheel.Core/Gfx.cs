using System.Globalization;
using System.Text;
using SkiaSharp;

namespace FormatWheel;

// Drawing layer shared by every view. All drawing code works in AppKit's coordinate space (y up),
// on a canvas the caller has flipped once; text is flipped back locally so glyphs stay upright.

public enum HudWeight { Medium = 0, Demi, Bold, Heavy }
public enum TextAlign { Left, Center, Right }

/// A typeface plus the faces used for characters it lacks (Chinese, symbols).
public sealed class FontSpec
{
    public required float Size { get; init; }
    public required SKTypeface Primary { get; init; }
    public SKTypeface[] Fallbacks { get; init; } = Array.Empty<SKTypeface>();

    public FontSpec WithSize(float size) => new() { Size = size, Primary = Primary, Fallbacks = Fallbacks };

    readonly Dictionary<int, SKTypeface> pick = new();

    public SKTypeface For(int codepoint)
    {
        if (pick.TryGetValue(codepoint, out var hit)) return hit;
        SKTypeface face = Primary;
        if (!Has(Primary, codepoint))
        {
            face = Fallbacks.FirstOrDefault(f => Has(f, codepoint))
                   ?? SKFontManager.Default.MatchCharacter(Primary.FamilyName, Primary.FontStyle, null, codepoint)
                   ?? Primary;
        }
        pick[codepoint] = face;
        return face;
    }

    static bool Has(SKTypeface face, int codepoint)
    {
        if (codepoint == ' ' || codepoint == ' ') return true;
        using var font = new SKFont(face);
        return font.GetGlyph(codepoint) != 0;
    }
}

public static class Fonts
{
    static readonly Dictionary<string, SKTypeface> cache = new();

    /// First installed family from `families`, at the given weight and width.
    public static SKTypeface Face(string[] families, int weight, SKFontStyleWidth width = SKFontStyleWidth.Normal, SKFontStyleSlant slant = SKFontStyleSlant.Upright)
    {
        var key = $"{string.Join(",", families)}|{weight}|{width}|{slant}";
        lock (cache)
        {
            if (cache.TryGetValue(key, out var hit)) return hit;
            SKTypeface? found = null;
            foreach (var family in families)
            {
                var face = SKFontManager.Default.MatchFamily(family, new SKFontStyle(weight, (int)width, slant));
                if (face != null && face.FamilyName.Equals(family, StringComparison.OrdinalIgnoreCase)) { found = face; break; }
                face?.Dispose();
            }
            found ??= SKTypeface.FromFamilyName(null, new SKFontStyle(weight, (int)width, slant)) ?? SKTypeface.Default;
            cache[key] = found;
            return found;
        }
    }

    // Windows first (Bahnschrift is condensed-capable and ships with Windows 10+), then the Mac faces
    // the original uses, so snapshots made on the Mac can be compared side by side.
    static readonly string[] HudLatin = { "Bahnschrift", "Avenir Next Condensed", "Arial Narrow" };
    static readonly string[] Cjk = { "Microsoft JhengHei UI", "Microsoft JhengHei", "PingFang TC", "Noto Sans CJK TC" };
    static readonly string[] Symbol = { "Segoe UI Symbol", "Segoe UI", "Apple Symbols", "Helvetica Neue" };

    static readonly int[] LatinWeights = { 500, 600, 700, 800 };
    static readonly int[] CjkWeights = { 400, 500, 700, 700 };

    static SKTypeface[] Fallback(int cjkWeight) => new[] { Face(Cjk, cjkWeight), Face(Symbol, 400) };

    /// Condensed HUD face (close to GTA's Chalet Comprimé) with JhengHei for Chinese.
    public static FontSpec Hud(double size, HudWeight weight = HudWeight.Demi) => new()
    {
        Size = (float)size,
        Primary = Face(HudLatin, LatinWeights[(int)weight], SKFontStyleWidth.Condensed),
        Fallbacks = Fallback(CjkWeights[(int)weight]),
    };

    /// Chunky face used for the big format labels inside the slots.
    public static FontSpec Badge(double size) => new()
    {
        Size = (float)size,
        Primary = Face(new[] { "Bahnschrift", "Helvetica Neue" }, Platform.IsWindows ? 700 : 900, SKFontStyleWidth.Condensed),
        Fallbacks = Fallback(700),
    };

    /// Face for the "MISSION PASSED" / "WASTED" splash.
    public static FontSpec Splash(double size) => new()
    {
        Size = (float)size,
        Primary = Face(new[] { "Impact", "Haettenschweiler" }, 400),
        Fallbacks = Fallback(700),
    };

    public static FontSpec Named(string[] families, double size, int weight = 700) => new()
    {
        Size = (float)size,
        Primary = Face(families, weight),
        Fallbacks = Fallback(weight),
    };

    /// Plain UI face (the system font on the Mac).
    public static FontSpec System(double size, int weight = 400) =>
        Named(new[] { "Segoe UI", "Microsoft JhengHei UI", "SF Pro Text", "Helvetica Neue" }, size, weight);
}

public sealed record TextStyle(FontSpec Font)
{
    public SKColor Color { get; init; } = SKColors.White;
    /// Width of the dark rim drawn outside the glyphs, in points.
    public double Outline { get; init; }
    public SKColor OutlineColor { get; init; } = Col.White(0, 0.82);
    public double Shadow { get; init; } = 3;
    public double Kern { get; init; }
    public TextAlign Align { get; init; } = TextAlign.Center;
    public bool Wraps { get; init; }
}

public static class Draw
{
    readonly record struct Run(string Text, SKTypeface Face);

    static IEnumerable<int> Codepoints(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                yield return char.ConvertToUtf32(s[i], s[i + 1]);
                i++;
            }
            else yield return s[i];
        }
    }

    static List<Run> Runs(string text, FontSpec font)
    {
        var runs = new List<Run>();
        var sb = new StringBuilder();
        SKTypeface? current = null;
        foreach (var cp in Codepoints(text))
        {
            var face = font.For(cp);
            if (current != null && face != current)
            {
                runs.Add(new Run(sb.ToString(), current));
                sb.Clear();
            }
            current = face;
            sb.Append(char.ConvertFromUtf32(cp));
        }
        if (current != null && sb.Length > 0) runs.Add(new Run(sb.ToString(), current));
        return runs;
    }

    static SKFont MakeFont(SKTypeface face, float size) => new(face, size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.None };

    static int Count(string s) => new StringInfo(s).LengthInTextElements;

    /// Advance width of one line, kerning included.
    public static double Width(string text, TextStyle style)
    {
        double w = 0;
        foreach (var run in Runs(text, style.Font))
        {
            using var f = MakeFont(run.Face, style.Font.Size);
            w += f.MeasureText(run.Text);
        }
        return w + style.Kern * Count(text);
    }

    /// (ascent, line height) for the faces this text actually uses — like AppKit's line fragments.
    static (double Ascent, double Height) Metrics(string text, FontSpec font)
    {
        double asc = 0, height = 0;
        var faces = Runs(text.Length == 0 ? " " : text, font).Select(r => r.Face).Distinct().ToList();
        if (faces.Count == 0) faces.Add(font.Primary);
        foreach (var face in faces)
        {
            using var f = MakeFont(face, font.Size);
            var m = f.Metrics;
            asc = Math.Max(asc, -m.Ascent);
            height = Math.Max(height, -m.Ascent + m.Descent + m.Leading);
        }
        return (asc, height);
    }

    /// Greedy word wrap: breaks at spaces, and anywhere between CJK characters.
    static List<string> Wrap(string text, TextStyle style, double width)
    {
        var lines = new List<string>();
        foreach (var para in text.Split('\n'))
        {
            var tokens = new List<string>();
            var sb = new StringBuilder();
            foreach (var cp in Codepoints(para))
            {
                var ch = char.ConvertFromUtf32(cp);
                if (TextFix.IsCJK(cp))
                {
                    if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); }
                    tokens.Add(ch);
                }
                else if (cp == ' ')
                {
                    sb.Append(ch);
                    tokens.Add(sb.ToString());
                    sb.Clear();
                }
                else sb.Append(ch);
            }
            if (sb.Length > 0) tokens.Add(sb.ToString());
            var line = "";
            foreach (var t in tokens)
            {
                if (line.Length > 0 && Width((line + t).TrimEnd(), style) > width)
                {
                    lines.Add(line.TrimEnd());
                    line = t.TrimStart();
                }
                else line += t;
            }
            lines.Add(line.TrimEnd());
        }
        return lines;
    }

    /// Shortens `text` with a middle ellipsis until it fits `width`.
    static string TruncateMiddle(string text, TextStyle style, double width)
    {
        if (Width(text, style) <= width) return text;
        var elements = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) elements.Add((string)e.Current);
        for (int keep = elements.Count - 1; keep > 0; keep--)
        {
            int head = (keep + 1) / 2, tail = keep - head;
            var s = string.Concat(elements.Take(head)) + "…" + string.Concat(elements.Skip(elements.Count - tail));
            if (Width(s, style) <= width) return s;
        }
        return "…";
    }

    public static SKSize Size(string text, TextStyle style, double? width = null)
    {
        if (style.Wraps && width is { } w)
        {
            var lines = Wrap(text, style, w);
            var (_, h) = Metrics(text, style.Font);
            var lineGap = 1.0;
            return new SKSize((float)Math.Ceiling(lines.Max(l => Width(l, style))), (float)Math.Ceiling(lines.Count * h + (lines.Count - 1) * lineGap));
        }
        var (_, height) = Metrics(text, style.Font);
        return new SKSize((float)Math.Ceiling(Width(text, style)), (float)Math.Ceiling(height));
    }

    /// Draws `text` centred on `point`, truncating (or wrapping) to `maxWidth`.
    public static SKRect Text(SKCanvas c, string text, TextStyle style, SKPoint center, double? maxWidth = null)
    {
        var s = Size(text, style, maxWidth);
        var w = (double)s.Width;
        if (maxWidth is { } mw) w = Math.Min(w + style.Outline * 2, mw);
        var rect = SKRect.Create((float)(center.X - w / 2), (float)(center.Y - s.Height / 2), (float)w, s.Height);
        DrawIn(c, text, style, rect);
        return rect;
    }

    /// Draws text inside `rect` (y-up rect: Top is the low edge), first line at the rect's high edge.
    public static void DrawIn(SKCanvas c, string text, TextStyle style, SKRect rect)
    {
        var lines = style.Wraps ? Wrap(text, style, rect.Width) : new List<string> { TruncateMiddle(text.Replace('\n', ' '), style, rect.Width + 0.5) };
        var (asc, lineH) = Metrics(text, style.Font);
        double top = rect.Bottom; // y-up: SKRect.Bottom is the larger y
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var baseline = top - asc - i * (lineH + (style.Wraps ? 1 : 0));
            if (style.Wraps && baseline - (lineH - asc) < rect.Top - 0.5) break;
            var lw = Width(line, style);
            double x = style.Align switch
            {
                TextAlign.Left => rect.Left,
                TextAlign.Right => rect.Right - lw,
                _ => rect.MidX - lw / 2,
            };
            Line(c, line, style, (float)x, (float)baseline);
        }
    }

    /// One line at a baseline (y-up).
    static void Line(SKCanvas c, string text, TextStyle style, float x, float baseline)
    {
        c.Save();
        c.Translate(x, baseline);
        c.Scale(1, -1);
        // One shadow for the whole line (like CoreText's), cast from a layer bounded to the text: a filter per
        // glyph (kerned text draws glyph by glyph) cost a blur each and let each shadow fall on the previous letter.
        using var shadow = style.Shadow > 0
            ? SKImageFilter.CreateDropShadow(0, 1, (float)(style.Shadow / 2), (float)(style.Shadow / 2), Col.White(0, 0.65))
            : null;
        void Shadowed(Action draw)
        {
            if (shadow == null) { draw(); return; }
            var size = (float)style.Font.Size;
            var pad = (float)(style.Shadow * 2 + style.Outline * 2 + 2);
            var bounds = new SKRect(-pad, -size * 1.25f - pad, Glyphs(null, text, style, null) + pad, size * 0.45f + pad);
            using var layer = new SKPaint { ImageFilter = shadow };
            c.SaveLayer(bounds, layer);
            draw();
            c.Restore();
        }
        if (style.Outline > 0)
        {
            // Round joins keep sharp letters (the W in "WASTED") from growing miter spikes.
            using var rim = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(style.Outline * 2),
                StrokeJoin = SKStrokeJoin.Round, Color = style.OutlineColor,
            };
            Shadowed(() => Glyphs(c, text, style, rim));
            using var fill = new SKPaint { IsAntialias = true, Color = style.Color };
            Glyphs(c, text, style, fill);
        }
        else
        {
            using var fill = new SKPaint { IsAntialias = true, Color = style.Color };
            Shadowed(() => Glyphs(c, text, style, fill));
        }
        c.Restore();
    }

    /// Draws the line at the pen origin (or only measures it when `c` is null); returns its advance.
    static float Glyphs(SKCanvas? c, string text, TextStyle style, SKPaint? paint)
    {
        float pen = 0;
        foreach (var run in Runs(text, style.Font))
        {
            using var f = MakeFont(run.Face, style.Font.Size);
            if (style.Kern == 0)
            {
                if (c != null) c.DrawText(run.Text, pen, 0, f, paint);
                pen += f.MeasureText(run.Text);
                continue;
            }
            var e = StringInfo.GetTextElementEnumerator(run.Text);
            while (e.MoveNext())
            {
                var piece = (string)e.Current;
                if (c != null) c.DrawText(piece, pen, 0, f, paint);
                pen += f.MeasureText(piece) + (float)style.Kern;
            }
        }
        return pen;
    }
}

public static class Geo
{
    /// Unit vector for an angle measured clockwise from 12 o'clock (y up).
    public static SKPoint Dir(double theta) => new((float)Math.Sin(theta), (float)Math.Cos(theta));

    public static SKPoint Point(SKPoint center, double radius, double theta)
    {
        var d = Dir(theta);
        return new SKPoint((float)(center.X + d.X * radius), (float)(center.Y + d.Y * radius));
    }

    /// Ring slice between radii `r0`..`r1`, from `t0` to `t1` (clockwise from 12 o'clock).
    public static SKPath Sector(SKPoint center, double r0, double r1, double t0, double t1)
    {
        var path = new SKPath();
        P.Arc(path, center.X, center.Y, r1, Math.PI / 2 - t0, Math.PI / 2 - t1, clockwise: true);
        P.Arc(path, center.X, center.Y, r0, Math.PI / 2 - t1, Math.PI / 2 - t0, clockwise: false);
        path.Close();
        return path;
    }

    public static SKPath Arc(SKPoint center, double radius, double t0, double t1)
    {
        var path = new SKPath();
        P.Arc(path, center.X, center.Y, radius, Math.PI / 2 - t0, Math.PI / 2 - t1, clockwise: true);
        return path;
    }
}

/// Core Graphics–style path helpers (angles in radians, y up).
public static class P
{
    const double Deg = 180 / Math.PI;

    /// CGPath.addArc(center:radius:startAngle:endAngle:clockwise:)
    public static void Arc(SKPath path, double cx, double cy, double r, double start, double end, bool clockwise)
    {
        double sweep;
        if (clockwise)
        {
            sweep = start - end;
            while (sweep < 0) sweep += Math.PI * 2;
            sweep = -sweep;
        }
        else
        {
            sweep = end - start;
            while (sweep < 0) sweep += Math.PI * 2;
        }
        var oval = new SKRect((float)(cx - r), (float)(cy - r), (float)(cx + r), (float)(cy + r));
        if (Math.Abs(sweep) >= Math.PI * 2 - 1e-6)
        {
            // Skia drops a full-circle arcTo; split it in two.
            path.ArcTo(oval, (float)(start * Deg), (float)(sweep / 2 * Deg), path.IsEmpty);
            path.ArcTo(oval, (float)((start + sweep / 2) * Deg), (float)(sweep / 2 * Deg), false);
            return;
        }
        path.ArcTo(oval, (float)(start * Deg), (float)(sweep * Deg), path.IsEmpty);
    }

    public static SKPath Rect(double x, double y, double w, double h, double r = 0)
    {
        var p = new SKPath();
        var box = SKRect.Create((float)x, (float)y, (float)w, (float)h);
        if (r > 0) p.AddRoundRect(box, (float)Math.Min(r, w / 2), (float)Math.Min(r, h / 2));
        else p.AddRect(box);
        return p;
    }

    public static SKPath Poly(params (double X, double Y)[] pts)
    {
        var p = new SKPath();
        p.MoveTo((float)pts[0].X, (float)pts[0].Y);
        foreach (var (x, y) in pts.Skip(1)) p.LineTo((float)x, (float)y);
        p.Close();
        return p;
    }

    public static SKPath Oval(double cx, double cy, double rx, double ry)
    {
        var p = new SKPath();
        p.AddOval(new SKRect((float)(cx - rx), (float)(cy - ry), (float)(cx + rx), (float)(cy + ry)));
        return p;
    }

    /// CGPath.copy(strokingWithWidth:…)
    public static SKPath Stroked(SKPath path, double width, SKStrokeCap cap = SKStrokeCap.Butt, SKStrokeJoin join = SKStrokeJoin.Round)
    {
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)width, StrokeCap = cap, StrokeJoin = join, StrokeMiter = 1 };
        var result = new SKPath();
        paint.GetFillPath(path, result);
        return result;
    }

    public static SKPoint Pt(double x, double y) => new((float)x, (float)y);

    /// Fills `path` with a vertical gradient from `top` (at the high y) to `bottom`.
    public static void Gradient(SKCanvas c, SKPath path, SKColor top, SKColor bottom)
    {
        var box = path.Bounds;
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, box.Bottom), new SKPoint(0, box.Top), new[] { top, bottom }, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Shader = shader };
        c.DrawPath(path, paint);
    }

    public static void Fill(SKCanvas c, SKPath path, SKColor color)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        c.DrawPath(path, paint);
    }

    public static void Stroke(SKCanvas c, SKPath path, SKColor color, double width, SKStrokeCap cap = SKStrokeCap.Round, SKStrokeJoin join = SKStrokeJoin.Round, float[]? dash = null)
    {
        using var effect = dash != null ? SKPathEffect.CreateDash(dash, 0) : null;
        using var paint = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, Color = color, StrokeWidth = (float)width,
            StrokeCap = cap, StrokeJoin = join, PathEffect = effect,
        };
        c.DrawPath(path, paint);
    }

    /// CGContext.setShadow + beginTransparencyLayer: everything until Restore() casts one shadow.
    /// `dy` and `blur` are in the current (y-up) space, as in Core Graphics.
    /// Pass `bounds` (current space) when the content is small: an unbounded layer covers, and blurs, the whole canvas.
    public static void ShadowLayer(SKCanvas c, double dy, double blur, SKColor color, double dx = 0, SKRect? bounds = null)
    {
        // CG's blur value is roughly two Gaussian sigmas.
        using var filter = SKImageFilter.CreateDropShadow((float)dx, (float)dy, (float)(blur / 2), (float)(blur / 2), color);
        using var paint = new SKPaint { ImageFilter = filter };
        if (bounds is { } b) c.SaveLayer(b, paint);
        else c.SaveLayer(paint);
    }
}

/// Small Swift-like helpers.
public static class Mathx
{
    public static double Clamp01(double v) => Math.Clamp(v, 0, 1);
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
