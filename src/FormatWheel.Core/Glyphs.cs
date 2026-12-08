using SkiaSharp;

namespace FormatWheel;

/// Slot icons that say what the format *is*: a page with a transparency strip for PNG, a framed
/// photo for JPG, a browser for WebP, a printer for TIFF… Drawn GTA-HUD style — light bodies,
/// dark rims, a few colour accents — in a 100×100 box with y up.
public sealed record Glyph(string Kind, string Text = "", SKColor Tint = default)
{
    public static Glyph Of(string id) => id switch
    {
        "img.to.png" or "pdf.to.png" => new("png"),
        "img.to.jpg" or "pdf.to.jpg" => new("jpg"),
        "img.to.heic" => new("heic"),
        "img.to.webp" => new("webp"),
        "img.to.avif" => new("avif"),
        "img.to.gif" => new("gif"),
        "img.to.tiff" => new("tiff"),
        "img.to.pdf" or "doc.to.pdf" => new("pdf"),
        "pdf.to.long" => new("longImage"),
        "pdf.to.docx" or "doc.to.docx" => new("word", "DOCX"),
        "doc.to.doc" => new("word", "DOC"),
        "pdf.to.txt" or "doc.to.txt" => new("text"),
        "pdf.to.md" or "doc.to.md" => new("markdown"),
        "pdf.to.rtf" or "doc.to.rtf" => new("rtf"),
        "pdf.to.html" or "doc.to.html" => new("html"),
        "doc.to.odt" => new("odt"),
        "vid.to.mp4" => new("clapper"),
        "vid.to.mov" => new("film"),
        "vid.to.hevc" => new("filmBadge", "H.265"),
        "vid.to.webm" => new("webVideo"),
        "vid.to.gif" => new("loop"),
        "vid.to.mp3" or "aud.to.mp3" => new("note", "MP3", Ink.Orange),
        "vid.to.m4a" or "aud.to.m4a" => new("note", "M4A", Ink.Blue),
        "vid.to.wav" or "aud.to.wav" => new("waves"),
        "aud.to.flac" => new("wavesBadge", "FLAC", Ink.Gold),
        "aud.to.aiff" => new("wavesBadge", "AIFF", Ink.Slate),
        "aud.to.opus" => new("voice"),
        "aud.to.alac" => new("vinyl"),
        "aud.to.m4r" => new("bell"),
        "img.half" => new("shrink"),
        "img.cutout" => new("cutout"),
        "img.ocr" or "pdf.ocr" => new("scan"),
        "img.mono" or "pdf.mono" => new("mono"),
        "img.rotate" or "pdf.rotate" => new("rotate"),
        "img.backdrop" => new("backdrop"),
        "pdf.split" => new("split"),
        "pdf.merge" => new("merge"),
        "vid.mute" => new("mute"),
        "vid.720p" => new("screen720"),
        "vid.cover" => new("cover"),
        "vid.fast" or "aud.fast" => new("fast"),
        "vid.slow" => new("slow"),
        "aud.mono" => new("speaker"),
        "aud.loud" => new("meter"),
        "doc.count" => new("counter"),
        "doc.copy" => new("clipboard"),
        "gen.zip" => new("zip"),
        "gen.path" => new("link"),
        "gen.name" => new("tag"),
        "gen.sha" => new("fingerprint"),
        _ when id.EndsWith(".compress") => new("compress"),
        _ when id.EndsWith(".strip") => new("unpin"),
        _ => new("text"),
    };

    /// Draws the icon fitted into `rect` (y-up), with a soft drop shadow under the whole group.
    public void Draw(SKCanvas c, SKRect rect)
    {
        // Icons are costly to paint on the CPU (gradients + a blurred shadow each), and the wheel
        // shows the same ones on every open, so a plain y-up scale is served from baked bitmaps.
        var m = c.TotalMatrix;
        var side = Math.Min(rect.Width, rect.Height);
        if (m.SkewX == 0 && m.SkewY == 0 && m.Persp0 == 0 && m.Persp1 == 0 && m.ScaleX > 0
            && Math.Abs(m.ScaleX + m.ScaleY) < 1e-4 && side > 0)
        {
            var q = (int)Math.Round(side * m.ScaleX * 4);
            var img = Baked(q);
            var dev = q / 4f;
            var box = dev * 1.7f;
            // Top-left of the box in device pixels (y-up: the top edge is the larger y).
            var tl = m.MapPoint(rect.MidX - side * 0.85f, rect.MidY + side * 0.85f);
            var x = MathF.Round(tl.X - (img.Width - box) / 2);
            var y = MathF.Round(tl.Y - (img.Height - box) / 2);
            c.Save();
            c.ResetMatrix();
            c.DrawImage(img, x, y);
            c.Restore();
            return;
        }
        Paint(c, rect);
    }

    static readonly Dictionary<(Glyph, int), SKImage> cache = new();

    /// Bakes every option's icon at `devicePx` (the on-screen icon side in pixels) ahead of the first open.
    public static void Warm(double devicePx)
    {
        var q = (int)Math.Round(devicePx * 4);
        foreach (var g in Catalog.AllIds().Select(Of).Distinct()) g.Baked(q);
    }

    SKImage Baked(int q)
    {
        lock (cache)
        {
            if (cache.TryGetValue((this, q), out var hit)) return hit;
            if (cache.Count > 400) { foreach (var i in cache.Values) i.Dispose(); cache.Clear(); }
            var dev = q / 4f;
            var n = (int)Math.Ceiling(dev * 1.7f);
            using var surface = SKSurface.Create(new SKImageInfo(n, n, SKColorType.Rgba8888, SKAlphaType.Premul));
            var k = surface.Canvas;
            k.Clear(SKColors.Transparent);
            k.Translate(0, n);
            k.Scale(1, -1);
            var o = (n - dev) / 2;
            Paint(k, SKRect.Create(o, o, dev, dev));
            var img = surface.Snapshot();
            cache[(this, q)] = img;
            return img;
        }
    }

    void Paint(SKCanvas c, SKRect rect)
    {
        var side = Math.Min(rect.Width, rect.Height);
        c.Save();
        // The icon stays inside its box; the margin leaves room for strokes and the blur.
        var margin = side * 0.35f;
        P.ShadowLayer(c, -side * 0.03, side * 0.09, Col.White(0, 0.55), bounds: SKRect.Inflate(SKRect.Create(rect.MidX - side / 2, rect.MidY - side / 2, side, side), margin, margin));
        c.Translate(rect.MidX - side / 2, rect.MidY - side / 2);
        c.Scale(side / 100f, side / 100f);
        new Painter(c).Paint(this);
        c.Restore();
        c.Restore();
    }
}

public static class Ink
{
    public static readonly SKColor Rim = Col.Rgb(0.10, 0.11, 0.13);
    public static readonly (SKColor, SKColor) Paper = (SKColors.White, Col.Rgb(0.85, 0.87, 0.90));
    public static readonly (SKColor, SKColor) Metal = (Col.Rgb(0.94, 0.95, 0.96), Col.Rgb(0.64, 0.67, 0.71));
    public static readonly (SKColor, SKColor) ShadowMetal = (Col.Rgb(0.80, 0.82, 0.85), Col.Rgb(0.55, 0.58, 0.62));
    public static readonly (SKColor, SKColor) Dark = (Col.Rgb(0.33, 0.35, 0.38), Col.Rgb(0.13, 0.14, 0.16));
    public static readonly (SKColor, SKColor) Sky = (Col.Rgb(0.33, 0.63, 0.93), Col.Rgb(0.78, 0.90, 0.99));
    public static readonly SKColor Sun = Col.Rgb(1.0, 0.82, 0.24);
    public static readonly SKColor HillBack = Col.Rgb(0.55, 0.80, 0.37);
    public static readonly SKColor HillFront = Col.Rgb(0.27, 0.60, 0.24);
    public static readonly SKColor Red = Col.Rgb(0.85, 0.19, 0.17);
    public static readonly SKColor Blue = Col.Rgb(0.17, 0.43, 0.82);
    public static readonly SKColor Word = Col.Rgb(0.16, 0.34, 0.62);
    public static readonly SKColor Orange = Col.Rgb(0.93, 0.45, 0.13);
    public static readonly SKColor Gold = Col.Rgb(0.92, 0.68, 0.14);
    public static readonly SKColor Teal = Col.Rgb(0.08, 0.57, 0.62);
    public static readonly SKColor Purple = Col.Rgb(0.50, 0.32, 0.78);
    public static readonly SKColor Green = Col.Rgb(0.22, 0.64, 0.33);
    public static readonly SKColor Slate = Col.Rgb(0.42, 0.45, 0.50);
    public static readonly SKColor InkC = Col.Rgb(0.20, 0.21, 0.24);
}

sealed class Painter
{
    readonly SKCanvas c;
    const double RimW = 3.6;

    public Painter(SKCanvas canvas) { c = canvas; }

    // MARK: Primitives

    static SKPath rr(double x, double y, double w, double h, double r = 0) => P.Rect(x, y, w, h, r);
    static SKPath poly(params (double, double)[] pts) => P.Poly(pts);
    static SKPath oval(double cx, double cy, double rx, double ry) => P.Oval(cx, cy, rx, ry);

    /// Fill (flat or top→bottom gradient) then the dark rim.
    void body(SKPath path, (SKColor, SKColor) colors, double? rim = null)
    {
        P.Gradient(c, path, colors.Item1, colors.Item2);
        outline(path, rim ?? RimW);
    }

    void solid(SKPath path, SKColor color, double? rim = null) =>
        body(path, (color.Mixed(SKColors.White, 0.18), color.Mixed(SKColors.Black, 0.12)), rim);

    void outline(SKPath path, double width)
    {
        if (width <= 0) return;
        P.Stroke(c, path, Ink.Rim, width);
    }

    void line((double, double)[] pts, SKColor? color = null, double width = 3, float[]? dash = null)
    {
        var p = new SKPath();
        p.MoveTo((float)pts[0].Item1, (float)pts[0].Item2);
        foreach (var (x, y) in pts.Skip(1)) p.LineTo((float)x, (float)y);
        P.Stroke(c, p, color ?? Ink.Rim, width, dash: dash);
    }

    void clipped(SKPath path, Action body)
    {
        c.Save();
        c.ClipPath(path, antialias: true);
        body();
        c.Restore();
    }

    void label(string s, double x, double y, double size, SKColor? color = null, FontSpec? font = null) =>
        FormatWheel.Draw.Text(c, s, new TextStyle(font ?? Fonts.Badge(size)) { Color = color ?? SKColors.White, Shadow = 0 }, P.Pt(x, y));

    void fillRect(double x, double y, double w, double h, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        c.DrawRect(SKRect.Create((float)x, (float)y, (float)w, (float)h), paint);
    }

    void fill(SKPath path, SKColor color) => P.Fill(c, path, color);

    // MARK: Building blocks

    /// A sheet of paper with a folded top-right corner; `inside` draws clipped to the sheet.
    void page(double x, double y, double w, double h, double fold = 17, Action? inside = null)
    {
        var sheet = poly((x, y), (x, y + h), (x + w - fold, y + h), (x + w, y + h - fold), (x + w, y));
        body(sheet, Ink.Paper, 0);
        clipped(sheet, inside ?? (() => { }));
        outline(sheet, RimW);
        var flap = poly((x + w - fold, y + h), (x + w - fold, y + h - fold), (x + w, y + h - fold));
        body(flap, Ink.ShadowMetal);
    }

    /// Blue sky, sun and two green hills.
    void landscape(double x, double y, double w, double h, bool gray = false)
    {
        var frame = rr(x, y, w, h, 1.5);
        SKColor tone(SKColor col)
        {
            if (!gray) return col;
            var l = (0.3 * col.Red + 0.59 * col.Green + 0.11 * col.Blue) / 255.0;
            return Col.White(l);
        }
        clipped(frame, () =>
        {
            P.Gradient(c, rr(x, y, w, h), tone(Ink.Sky.Item1), tone(Ink.Sky.Item2));
            fill(oval(x + w * 0.74, y + h * 0.72, h * 0.13, h * 0.13), tone(Ink.Sun));
            fill(poly((x - 2, y), (x - 2, y + h * 0.35), (x + w * 0.32, y + h * 0.66), (x + w * 0.62, y + h * 0.3), (x + w + 2, y + h * 0.2), (x + w + 2, y)), tone(Ink.HillBack));
            fill(poly((x - 2, y), (x - 2, y + h * 0.12), (x + w * 0.5, y + h * 0.4), (x + w + 2, y + h * 0.1), (x + w + 2, y)), tone(Ink.HillFront));
        });
        outline(frame, 2.6);
    }

    void badge(double x, double y, double w, double h, SKColor color, string text, double? size = null)
    {
        solid(rr(x, y, w, h, 3), color, 3);
        label(text, x + w / 2, y + h / 2, size ?? h * 0.74);
    }

    void textLines(double x, double y, double w, int rows, double gap = 8, bool first = false)
    {
        for (int i = 0; i < rows; i++)
        {
            var width = i == rows - 1 ? w * 0.6 : w;
            var bold = i == 0 && first;
            line(new[] { (x, y - i * gap), (x + width, y - i * gap) }, bold ? Ink.InkC : Ink.Slate.Alpha(0.8), bold ? 4.2 : 3);
        }
    }

    void checker(double x, double y, double w, double h, double cell = 6)
    {
        fillRect(x, y, w, h, SKColors.White);
        int row = 0;
        for (var cy = y; cy < y + h; cy += cell, row++)
            for (var cx = x + (row % 2 == 0 ? 0 : cell); cx < x + w; cx += cell * 2)
                fillRect(cx, cy, cell, cell, Col.White(0.62));
    }

    void browser(double x, double y, double w, double h, Action inside)
    {
        var window = rr(x, y, w, h, 6);
        body(window, Ink.Paper, 0);
        clipped(window, () =>
        {
            fillRect(x, y + h - 15, w, 15, Ink.ShadowMetal.Item1);
            inside();
        });
        line(new[] { (x, y + h - 15), (x + w, y + h - 15) }, width: 2.6);
        for (int k = 0; k < 3; k++) fill(oval(x + 9 + k * 8, y + h - 7.5, 2.6, 2.6), Ink.Rim);
        outline(window, RimW);
    }

    void globe(double cx, double cy, double r)
    {
        body(oval(cx, cy, r, r), (Col.Rgb(0.88, 0.93, 0.98), Col.Rgb(0.66, 0.77, 0.90)), 3);
        clipped(oval(cx, cy, r, r), () =>
        {
            outline(oval(cx, cy, r * 0.45, r), 2.2);
            outline(oval(cx, cy, r, r * 0.42), 2.2);
            line(new[] { (cx - r, cy), (cx + r, cy) }, width: 2.2);
            line(new[] { (cx, cy - r), (cx, cy + r) }, width: 2.2);
        });
        outline(oval(cx, cy, r, r), 3);
    }

    void play(double cx, double cy, double s, SKColor? color = null) =>
        solid(poly((cx - s * 0.42, cy - s * 0.5), (cx - s * 0.42, cy + s * 0.5), (cx + s * 0.52, cy)), color ?? SKColors.White, 2.8);

    /// A film strip with perforated edges left and right; returns the picture window.
    SKRect film(double x, double y, double w, double h)
    {
        body(rr(x, y, w, h, 5), Ink.Dark);
        foreach (var side in new[] { x + 3, x + w - 11 })
            for (var hy = y + 6; hy + 6 < y + h - 3; hy += 10)
                fill(rr(side, hy, 8, 6, 1.5), Col.White(0.9));
        var window = SKRect.Create((float)(x + 15), (float)(y + 6), (float)(w - 30), (float)(h - 12));
        body(rr(window.Left, window.Top, window.Width, window.Height, 3), (Col.Rgb(0.42, 0.45, 0.50), Col.Rgb(0.22, 0.24, 0.27)), 2.6);
        return window;
    }

    void arrow(SKPoint a, SKPoint b, double shaft = 8, double head = 18, SKColor? color = null)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        double ux = dx / len, uy = dy / len, nx = -uy, ny = ux;
        double neckX = b.X - ux * head, neckY = b.Y - uy * head;
        var p = poly(
            (a.X + nx * shaft / 2, a.Y + ny * shaft / 2), (neckX + nx * shaft / 2, neckY + ny * shaft / 2),
            (neckX + nx * head * 0.62, neckY + ny * head * 0.62), (b.X, b.Y),
            (neckX - nx * head * 0.62, neckY - ny * head * 0.62), (neckX - nx * shaft / 2, neckY - ny * shaft / 2),
            (a.X - nx * shaft / 2, a.Y - ny * shaft / 2));
        solid(p, color ?? SKColors.White, 3);
    }

    void frame(double x, double y, double w, double h, bool gray = false)
    {
        body(rr(x, y, w, h, 4), Ink.Metal);
        landscape(x + 6, y + 6, w - 12, h - 12, gray);
    }

    void waveBars(double x, double y, double w, double h, SKColor color)
    {
        double[] heights = { 0.25, 0.55, 0.85, 0.45, 1, 0.65, 0.3, 0.75, 0.4 };
        var step = w / heights.Length;
        for (int i = 0; i < heights.Length; i++)
        {
            var bh = h * heights[i];
            fill(rr(x + i * step + step * 0.22, y + (h - bh) / 2, step * 0.56, bh, step * 0.28), color);
        }
    }

    void rotated(double tx, double ty, double radians, Action body)
    {
        c.Save();
        c.Translate((float)tx, (float)ty);
        c.RotateRadians((float)radians);
        body();
        c.Restore();
    }

    /// Stand-in for the SF Symbol "scissors": two finger rings and crossed blades pointing right.
    void scissors(double x, double y, double w, double h, SKColor color)
    {
        double sx = w / 30, sy = h / 28;
        SKPath ring(double cx, double cy) => oval(x + cx * sx, y + cy * sy, 5.2 * sx, 5.2 * sy);
        var blades = new SKPath();
        blades.MoveTo((float)(x + 8 * sx), (float)(y + 9 * sy));
        blades.LineTo((float)(x + 29 * sx), (float)(y + 21 * sy));
        blades.MoveTo((float)(x + 8 * sx), (float)(y + 19 * sy));
        blades.LineTo((float)(x + 29 * sx), (float)(y + 7 * sy));
        P.Stroke(c, blades, color, 4.2 * sx, SKStrokeCap.Round);
        P.Stroke(c, ring(6, 7), color, 3.4 * sx);
        P.Stroke(c, ring(6, 21), color, 3.4 * sx);
        fill(oval(x + 15.5 * sx, y + 14 * sy, 1.8 * sx, 1.8 * sy), SKColors.White);
    }

    static SKPoint pt(double x, double y) => P.Pt(x, y);

    /// The bold "♫" of the Mac's system font, drawn as shapes so it doesn't depend on installed fonts.
    void beamedNotes(SKColor color)
    {
        foreach (var (hx, hy) in new[] { (36.5, 47.5), (60.5, 51.5) })
            rotated(hx, hy, 0.38, () => fill(oval(0, 0, 7.6, 5.6), color));
        fill(rr(41.6, 48, 3.6, 33), color);
        fill(rr(65.6, 52, 3.6, 33), color);
        fill(poly((41.6, 73), (69.2, 79), (69.2, 87), (41.6, 81)), color);
    }

    // MARK: Glyphs

    public void Paint(Glyph glyph)
    {
        switch (glyph.Kind)
        {
            case "png":
                page(18, 6, 62, 88, inside: () =>
                {
                    checker(62, 6, 18, 74);
                    line(new[] { (62.0, 6.0), (62.0, 78.0) }, width: 2.4);
                });
                landscape(25, 34, 33, 30);
                break;

            case "jpg":
                frame(8, 16, 84, 68);
                break;

            case "heic":
                page(20, 6, 60, 88, inside: () => textLines(29, 76, 30, 2));
                badge(11, 26, 78, 26, Ink.Blue, "HEIC");
                break;

            case "pdf":
                page(20, 6, 60, 88, inside: () => textLines(29, 76, 30, 2));
                badge(11, 26, 78, 26, Ink.Red, "PDF");
                break;

            case "webp":
                browser(7, 14, 86, 72, () => globe(50, 41, 20));
                break;

            case "avif":
                page(14, 10, 60, 86);
                landscape(21, 40, 34, 30);
                arrow(pt(62, 38), pt(92, 6), 9, 20);
                break;

            case "gif":
            case "film":
            {
                var w = film(6, 18, 88, 64);
                play(w.MidX + 2, w.MidY, 26);
                break;
            }

            case "tiff":
                body(rr(27, 52, 46, 40, 2), Ink.Paper);
                textLines(34, 82, 32, 2, 8);
                body(rr(8, 26, 84, 38, 8), Ink.Metal);
                line(new[] { (22.0, 56.0), (78.0, 56.0) }, width: 3);
                fill(oval(80, 40, 3.6, 3.6), Col.Rgb(0.35, 0.85, 0.40));
                outline(oval(80, 40, 3.6, 3.6), 1.8);
                body(rr(20, 8, 60, 22, 2), Ink.Paper);
                textLines(28, 22, 44, 2, 7);
                break;

            case "longImage":
                body(rr(30, 2, 40, 96, 3), Ink.Paper);
                foreach (var y in new double[] { 68, 37, 6 }) landscape(35, y + 2, 30, 24);
                break;

            case "word":
                page(20, 6, 60, 88, inside: () => textLines(29, 78, 34, 3));
                badge(11, 22, 78, 26, Ink.Word, glyph.Text, glyph.Text.Length > 3 ? 18 : 20);
                break;

            case "text":
                page(20, 6, 60, 88, inside: () => textLines(29, 76, 36, 7, 8.5));
                break;

            case "markdown":
                page(20, 6, 60, 88);
                solid(rr(24, 28, 52, 34, 5), Ink.InkC, 3);
                label("M↓", 50, 45, 24);
                break;

            case "rtf":
                page(20, 6, 60, 88, inside: () => textLines(29, 78, 34, 3, first: true));
                badge(11, 22, 78, 26, Ink.Purple, "RTF");
                break;

            case "html":
                browser(7, 14, 86, 72, () => label("</>", 50, 41, 34, Ink.Orange));
                break;

            case "odt":
                page(20, 6, 60, 88, inside: () => textLines(29, 78, 34, 3));
                badge(11, 22, 78, 26, Ink.Teal, "ODT");
                break;

            case "clapper":
                body(rr(10, 10, 80, 54, 5), Ink.Dark);
                play(52, 37, 24);
                rotated(10, 66, 0.18, () =>
                {
                    var stick = rr(0, 0, 80, 16, 3);
                    body(stick, Ink.Dark, 0);
                    clipped(stick, () =>
                    {
                        for (int k = 0; k < 5; k++)
                        {
                            double sx = k * 18 + 4;
                            fill(poly((sx, 0), (sx + 9, 0), (sx + 17, 16), (sx + 8, 16)), SKColors.White);
                        }
                    });
                    outline(stick, RimW);
                });
                body(rr(8, 62, 84, 6, 2), Ink.Dark);
                break;

            case "filmBadge":
                film(6, 24, 88, 62);
                badge(22, 8, 56, 24, Ink.Green, glyph.Text, 17);
                break;

            case "webVideo":
                browser(7, 14, 86, 72, () =>
                {
                    solid(rr(30, 26, 40, 28, 8), Ink.Red, 3);
                    play(51, 40, 16);
                });
                break;

            case "loop":
            {
                body(rr(8, 14, 84, 70, 6), Ink.Metal);
                body(rr(15, 21, 70, 56, 3), Ink.Dark, 2.6);
                var arc = new SKPath();
                P.Arc(arc, 50, 49, 18, 0.5, 0.5 + Math.PI * 1.55, clockwise: false);
                var band = P.Stroked(arc, 7);
                fill(band, SKColors.White);
                outline(band, 2.2);
                arrow(pt(66, 60), pt(62, 72), 0.1, 14);
                label("GIF", 50, 49, 14);
                break;
            }

            case "note":
                page(20, 10, 60, 84);
                beamedNotes(Ink.InkC);
                badge(11, 16, 78, 26, glyph.Tint, glyph.Text);
                break;

            case "waves":
                body(rr(6, 22, 88, 56, 8), Ink.Dark);
                waveBars(14, 30, 72, 40, Col.Rgb(0.55, 0.80, 1));
                break;

            case "wavesBadge":
                body(rr(6, 30, 88, 56, 8), Ink.Dark);
                waveBars(14, 38, 72, 40, Col.Rgb(0.55, 0.80, 1));
                badge(24, 6, 52, 24, glyph.Tint, glyph.Text, 17);
                break;

            case "voice":
            {
                var bubble = new SKPath();
                bubble.MoveTo(22, 26);
                bubble.LineTo(13, 8);
                bubble.LineTo(40, 26);
                bubble.LineTo(80, 26);
                bubble.ArcTo(new SKPoint(94, 26), new SKPoint(94, 40), 14);
                bubble.LineTo(94, 72);
                bubble.ArcTo(new SKPoint(94, 86), new SKPoint(80, 86), 14);
                bubble.LineTo(20, 86);
                bubble.ArcTo(new SKPoint(6, 86), new SKPoint(6, 72), 14);
                bubble.LineTo(6, 40);
                bubble.ArcTo(new SKPoint(6, 26), new SKPoint(22, 26), 14);
                bubble.Close();
                body(bubble, Ink.Paper);
                waveBars(16, 36, 68, 40, Ink.Teal);
                break;
            }

            case "vinyl":
            {
                body(oval(50, 50, 44, 44), Ink.Dark);
                foreach (var r in new double[] { 36, 29, 22 }) outline(oval(50, 50, r, r), 1.2);
                var shine = new SKPath();
                P.Arc(shine, 50, 50, 32, 2.2, 2.9, clockwise: false);
                P.Stroke(c, shine, Col.White(1, 0.35), 3, SKStrokeCap.Butt);
                solid(oval(50, 50, 14, 14), Ink.Gold, 2.6);
                body(oval(50, 50, 3.5, 3.5), Ink.Dark, 1.6);
                break;
            }

            case "bell":
            {
                var bell = new SKPath();
                bell.MoveTo(16, 26);
                bell.LineTo(84, 26);
                bell.CubicTo(76, 32, 72, 40, 70, 52);
                bell.CubicTo(68, 92, 32, 92, 30, 52);
                bell.CubicTo(28, 40, 24, 32, 16, 26);
                bell.Close();
                body(oval(50, 18, 9, 9), Ink.Metal);
                body(bell, (Col.Rgb(1, 0.88, 0.45), Col.Rgb(0.88, 0.62, 0.12)));
                body(rr(46, 84, 8, 8, 3), Ink.Metal, 2.4);
                foreach (var (a0, a1) in new[] { (Math.PI * 0.83, Math.PI * 1.07), (-Math.PI * 0.07, Math.PI * 0.17) })
                {
                    var wave = new SKPath();
                    P.Arc(wave, 50, 56, 44, a0, a1, clockwise: false);
                    P.Stroke(c, wave, Ink.Rim, 4);
                }
                break;
            }

            case "compress":
                page(32, 12, 36, 76, 12, () => textLines(38, 74, 22, 6, 9));
                arrow(pt(2, 50), pt(30, 50), 9, 18);
                arrow(pt(98, 50), pt(70, 50), 9, 18);
                break;

            case "shrink":
                frame(4, 30, 64, 52);
                body(oval(70, 38, 17, 17), (Col.Rgb(0.90, 0.95, 1, 0.95), Col.Rgb(0.68, 0.80, 0.92, 0.95)));
                line(new[] { (62.0, 38.0), (78.0, 38.0) }, width: 5);
                body(poly((80, 25), (84, 21), (97, 8), (93, 4), (80, 17), (76, 21)), Ink.Dark);
                break;

            case "cutout":
            {
                var card = rr(8, 8, 84, 84, 6);
                clipped(card, () => checker(8, 8, 84, 84, 8));
                outline(card, RimW);
                body(oval(50, 60, 15, 16), (Col.Rgb(1, 0.86, 0.72), Col.Rgb(0.93, 0.70, 0.55)));
                var torso = new SKPath();
                torso.MoveTo(18, 8);
                torso.CubicTo(20, 52, 80, 52, 82, 8);
                torso.Close();
                body(torso, (Col.Rgb(0.35, 0.55, 0.92), Col.Rgb(0.18, 0.32, 0.70)));
                P.Stroke(c, oval(50, 60, 21, 22), SKColors.White, 2.6, SKStrokeCap.Butt, SKStrokeJoin.Miter, new float[] { 5, 4 });
                break;
            }

            case "scan":
                page(24, 10, 52, 80, 14);
                label("T", 50, 48, 46, Ink.InkC, Fonts.Named(new[] { "Georgia" }, 46, 700));
                foreach (var (cx, cy, sx, sy) in new (double, double, double, double)[] { (10, 92, 1, -1), (90, 92, -1, -1), (10, 8, 1, 1), (90, 8, -1, 1) })
                    line(new[] { (cx, cy + sy * 16), (cx, cy), (cx + sx * 16, cy) }, Ink.Blue, 6);
                break;

            case "mono":
                body(rr(8, 16, 84, 68, 4), Ink.Metal);
                landscape(14, 22, 72, 56);
                clipped(rr(14, 22, 36, 56), () => landscape(14, 22, 72, 56, gray: true));
                line(new[] { (50.0, 22.0), (50.0, 78.0) }, width: 2.6);
                break;

            case "rotate":
            {
                rotated(46, 46, -0.26, () => frame(-34, -26, 68, 54));
                var arc = new SKPath();
                P.Arc(arc, 50, 50, 44, 1.75, 0.55, clockwise: true);
                solid(P.Stroked(arc, 7), SKColors.White, 2.6);
                arrow(pt(84, 76), pt(92, 62), 0.1, 15);
                break;
            }

            case "unpin":
            {
                var pin = new SKPath();
                pin.MoveTo(50, 4);
                pin.CubicTo(38, 24, 22, 40, 22, 62);
                P.Arc(pin, 50, 62, 28, Math.PI, 0, clockwise: true);
                pin.CubicTo(78, 40, 62, 24, 50, 4);
                pin.Close();
                solid(pin, Ink.Red);
                body(oval(50, 62, 11, 11), Ink.Paper, 2.8);
                solid(poly((10, 14), (16, 8), (92, 84), (86, 90)), SKColors.White, 3);
                break;
            }

            case "backdrop":
            {
                var card = rr(4, 4, 92, 92, 14);
                using (var shader = SKShader.CreateLinearGradient(pt(4, 96), pt(96, 4),
                           new[] { Col.Rgb(0.98, 0.36, 0.52), Col.Rgb(1, 0.62, 0.36), Col.Rgb(1, 0.82, 0.42) }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp))
                using (var paint = new SKPaint { IsAntialias = true, Shader = shader })
                    c.DrawPath(card, paint);
                outline(card, RimW);
                c.Save();
                P.ShadowLayer(c, -3, 6, Col.White(0, 0.35));
                body(rr(18, 22, 64, 54, 6), Ink.Paper, 2.6);
                c.Restore();
                c.Restore();
                landscape(23, 27, 54, 44);
                break;
            }

            case "split":
                page(22, 6, 56, 88, inside: () => textLines(30, 80, 32, 3));
                line(new[] { (30.0, 46.0), (94.0, 46.0) }, Ink.Red, 4, new float[] { 7, 5 });
                scissors(0, 32, 30, 28, Ink.InkC);
                break;

            case "merge":
                page(36, 22, 50, 72, 14, () => textLines(43, 80, 30, 3));
                page(14, 6, 50, 72, 14, () => textLines(21, 64, 30, 4));
                solid(oval(74, 22, 16, 16), Ink.Green, 3);
                label("+", 74, 23, 30);
                break;

            case "mute":
                body(poly((10, 36), (30, 36), (52, 16), (52, 84), (30, 64), (10, 64)), Ink.Metal);
                line(new[] { (62.0, 34.0), (90.0, 66.0) }, Ink.Red, 8);
                line(new[] { (90.0, 34.0), (62.0, 66.0) }, Ink.Red, 8);
                break;

            case "screen720":
                body(rr(30, 6, 40, 10, 3), Ink.Metal, 3);
                body(rr(44, 14, 12, 12), Ink.ShadowMetal, 2.6);
                body(rr(4, 24, 92, 64, 6), Ink.Dark);
                label("720P", 50, 56, 30);
                break;

            case "cover":
                film(4, 36, 62, 58);
                frame(34, 6, 62, 50);
                break;

            case "fast":
                solid(poly((8, 16), (52, 50), (8, 84)), Ink.Gold);
                solid(poly((48, 16), (92, 50), (48, 84)), Ink.Gold);
                break;

            case "slow":
            {
                body(rr(20, 86, 60, 8, 3), Ink.Dark);
                body(rr(20, 6, 60, 8, 3), Ink.Dark);
                var glass = poly((26, 86), (74, 86), (54, 50), (74, 14), (26, 14), (46, 50));
                body(glass, (Col.Rgb(0.92, 0.96, 1), Col.Rgb(0.75, 0.84, 0.94)));
                solid(poly((36, 76), (64, 76), (50, 56)), Ink.Gold, 0);
                solid(poly((32, 18), (68, 18), (50, 36)), Ink.Gold, 0);
                outline(glass, RimW);
                break;
            }

            case "speaker":
            {
                body(poly((8, 36), (28, 36), (50, 16), (50, 84), (28, 64), (8, 64)), Ink.Metal);
                var wave = new SKPath();
                P.Arc(wave, 52, 50, 22, -0.8, 0.8, clockwise: false);
                P.Stroke(c, wave, Ink.Rim, 6);
                label("1", 84, 50, 30, SKColors.White);
                break;
            }

            case "meter":
            {
                body(rr(6, 8, 88, 84, 8), Ink.Dark);
                var colors = new[] { Ink.Green, Ink.Green, Ink.Gold, Ink.Orange, Ink.Red };
                for (int i = 0; i < 5; i++) solid(rr(16 + i * 15, 16, 10, 14 + i * 13, 2), colors[i], 2);
                line(new[] { (14.0, 72.0), (86.0, 72.0) }, Col.White(1, 0.8), 2.4);
                break;
            }

            case "counter":
                body(rr(6, 18, 88, 64, 8), Ink.Paper);
                label("123", 50, 50, 42, Ink.InkC);
                break;

            case "clipboard":
                body(rr(16, 4, 68, 86, 6), (Col.Rgb(0.85, 0.66, 0.42), Col.Rgb(0.66, 0.46, 0.26)));
                body(rr(24, 10, 52, 68, 2), Ink.Paper, 2.6);
                textLines(31, 66, 38, 5, 10);
                body(rr(36, 80, 28, 14, 4), Ink.Metal, 3);
                break;

            case "zip":
                body(poly((6, 12), (6, 82), (36, 82), (44, 74), (94, 74), (94, 12)), (Col.Rgb(1, 0.86, 0.45), Col.Rgb(0.90, 0.66, 0.20)));
                for (int k = 0; k < 7; k++) body(rr(k % 2 == 0 ? 44 : 50, 66 - k * 8, 6, 5, 1), Ink.Dark, 1.4);
                body(rr(42, 14, 16, 12, 3), Ink.Metal, 2.6);
                break;

            case "link":
                foreach (var (cx, cy) in new[] { (36.0, 36.0), (64.0, 64.0) })
                    rotated(cx, cy, Math.PI / 4, () => body(P.Stroked(rr(-26, -12, 52, 24, 12), 9, SKStrokeCap.Round), Ink.Metal, 2.6));
                break;

            case "tag":
                body(poly((6, 34), (30, 10), (94, 10), (94, 58), (30, 58)), Ink.Paper);
                outline(oval(24, 34, 5, 5), 3);
                label("Aa", 62, 34, 32, Ink.InkC);
                break;

            case "fingerprint":
            {
                var shield = new SKPath();
                shield.MoveTo(50, 96);
                shield.CubicTo(36, 88, 24, 84, 12, 80);
                shield.CubicTo(10, 40, 24, 18, 50, 4);
                shield.CubicTo(76, 18, 90, 40, 88, 80);
                shield.CubicTo(76, 84, 64, 88, 50, 96);
                shield.Close();
                body(shield, Ink.Metal);
                label("#", 50, 50, 52, Ink.Blue);
                break;
            }
        }
    }
}
