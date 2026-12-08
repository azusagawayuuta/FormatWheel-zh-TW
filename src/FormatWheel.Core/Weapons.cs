using SkiaSharp;

namespace FormatWheel;

/// Each wheel slot shows a weapon silhouette, like GTA's weapon wheel, and plays its handling
/// sound when the action succeeds. Shapes are side profiles, muzzle to the right, in loose units.
public enum Weapon
{
    Pistol, SilencedPistol, MicroSMG, Smg, Rifle, Sniper, Shotgun, Rpg, Minigun,
    Grenade, StickyBomb, Molotov, Knife, Bat, Wrench, Flashlight, SprayCan, Knuckles, JerryCan,
}

public enum SfxKind
{
    Open, Tick, Page, Passed, Wasted, Denied, Wanted, Evaded,
    RackPistol, RackRifle, RackBolt, RackPump, RackHeavy, PinPull, BladeDraw, MeleeSwing,
}

public static class Weapons
{
    public static string Title(this Weapon w) => w switch
    {
        Weapon.Pistol => "手槍",
        Weapon.SilencedPistol => "消音手槍",
        Weapon.MicroSMG => "微型衝鋒槍",
        Weapon.Smg => "衝鋒槍",
        Weapon.Rifle => "突擊步槍",
        Weapon.Sniper => "狙擊步槍",
        Weapon.Shotgun => "泵動霰彈槍",
        Weapon.Rpg => "火箭筒",
        Weapon.Minigun => "加特林",
        Weapon.Grenade => "手雷",
        Weapon.StickyBomb => "粘彈",
        Weapon.Molotov => "燃燒瓶",
        Weapon.Knife => "匕首",
        Weapon.Bat => "球棒",
        Weapon.Wrench => "扳手",
        Weapon.Flashlight => "手電筒",
        Weapon.SprayCan => "噴漆罐",
        Weapon.Knuckles => "指虎",
        _ => "汽油桶",
    };

    /// The Swift case name (shown on the contact sheet).
    public static string RawName(this Weapon w)
    {
        var s = w.ToString();
        return s == "MicroSMG" ? "microSMG" : char.ToLowerInvariant(s[0]) + s[1..];
    }

    public static SfxKind Sound(this Weapon w) => w switch
    {
        Weapon.Pistol or Weapon.SilencedPistol or Weapon.MicroSMG or Weapon.Smg => SfxKind.RackPistol,
        Weapon.Rifle => SfxKind.RackRifle,
        Weapon.Sniper => SfxKind.RackBolt,
        Weapon.Shotgun => SfxKind.RackPump,
        Weapon.Rpg or Weapon.Minigun or Weapon.JerryCan => SfxKind.RackHeavy,
        Weapon.Grenade or Weapon.StickyBomb or Weapon.Molotov => SfxKind.PinPull,
        Weapon.Knife => SfxKind.BladeDraw,
        _ => SfxKind.MeleeSwing,
    };

    /// Which weapon a wheel option wears. Formats get guns, tools get gear that fits the job.
    public static Weapon Of(string id)
    {
        if (Table.TryGetValue(id, out var hit)) return hit;
        if (id.EndsWith(".strip")) return Weapon.SilencedPistol;
        if (id.EndsWith(".compress")) return Weapon.Grenade;
        return Weapon.Pistol;
    }

    static readonly Dictionary<string, Weapon> Table = new()
    {
        ["img.to.png"] = Weapon.Rifle, ["img.to.jpg"] = Weapon.Pistol, ["img.to.heic"] = Weapon.MicroSMG, ["img.to.webp"] = Weapon.Smg,
        ["img.to.pdf"] = Weapon.Rpg, ["img.to.avif"] = Weapon.Sniper, ["img.to.gif"] = Weapon.Shotgun, ["img.to.tiff"] = Weapon.Minigun,
        ["img.half"] = Weapon.Knuckles, ["img.cutout"] = Weapon.Knife, ["img.ocr"] = Weapon.Flashlight, ["img.mono"] = Weapon.Bat,
        ["img.rotate"] = Weapon.Wrench, ["img.backdrop"] = Weapon.SprayCan,
        ["pdf.to.png"] = Weapon.Rifle, ["pdf.to.jpg"] = Weapon.Pistol, ["pdf.to.long"] = Weapon.Sniper, ["pdf.to.docx"] = Weapon.Shotgun,
        ["pdf.to.txt"] = Weapon.Knuckles, ["pdf.to.md"] = Weapon.Smg, ["pdf.to.rtf"] = Weapon.MicroSMG, ["pdf.to.html"] = Weapon.Rpg,
        ["pdf.split"] = Weapon.Knife, ["pdf.merge"] = Weapon.StickyBomb, ["pdf.rotate"] = Weapon.Wrench, ["pdf.mono"] = Weapon.Bat, ["pdf.ocr"] = Weapon.Flashlight,
        ["vid.to.mp4"] = Weapon.Rifle, ["vid.to.mov"] = Weapon.Pistol, ["vid.to.hevc"] = Weapon.Sniper, ["vid.to.webm"] = Weapon.Smg,
        ["vid.to.gif"] = Weapon.Shotgun, ["vid.to.mp3"] = Weapon.MicroSMG, ["vid.to.m4a"] = Weapon.Molotov, ["vid.to.wav"] = Weapon.Minigun,
        ["vid.mute"] = Weapon.SilencedPistol, ["vid.720p"] = Weapon.Wrench, ["vid.cover"] = Weapon.Flashlight, ["vid.fast"] = Weapon.Smg,
        ["vid.slow"] = Weapon.Sniper, ["vid.strip"] = Weapon.Molotov,
        ["aud.to.mp3"] = Weapon.Pistol, ["aud.to.m4a"] = Weapon.MicroSMG, ["aud.to.wav"] = Weapon.Minigun, ["aud.to.flac"] = Weapon.Rifle,
        ["aud.to.aiff"] = Weapon.Shotgun, ["aud.to.opus"] = Weapon.Sniper, ["aud.to.alac"] = Weapon.Smg, ["aud.to.m4r"] = Weapon.StickyBomb,
        ["aud.mono"] = Weapon.Knife, ["aud.loud"] = Weapon.Bat, ["aud.fast"] = Weapon.Smg,
        ["doc.to.pdf"] = Weapon.Rpg, ["doc.to.docx"] = Weapon.Rifle, ["doc.to.txt"] = Weapon.Knuckles, ["doc.to.md"] = Weapon.Smg,
        ["doc.to.html"] = Weapon.Molotov, ["doc.to.rtf"] = Weapon.MicroSMG, ["doc.to.odt"] = Weapon.Shotgun, ["doc.to.doc"] = Weapon.Pistol,
        ["doc.count"] = Weapon.Flashlight, ["doc.copy"] = Weapon.Knife,
        ["gen.zip"] = Weapon.JerryCan, ["gen.path"] = Weapon.Knuckles, ["gen.name"] = Weapon.Knife, ["gen.sha"] = Weapon.Wrench,
    };

    // MARK: - Drawing

    static readonly Dictionary<Weapon, (List<SKPath> Shapes, SKPath Detail)> cache = new();

    static (List<SKPath> Shapes, SKPath Detail) Art(Weapon w)
    {
        lock (cache)
        {
            if (cache.TryGetValue(w, out var hit)) return hit;
            var pen = new Pen();
            Sketch(w, pen);
            return cache[w] = (pen.Shapes, pen.Detail);
        }
    }

    /// Draws the silhouette fitted into `rect` (y-up): dark rim, white body with a soft top light, panel lines.
    public static void Draw(this Weapon weapon, SKCanvas c, SKRect rect, double rim, double alpha = 1)
    {
        var (pieces, detail) = Art(weapon);
        var box = pieces.Select(p => p.TightBounds).Aggregate((a, b) => SKRect.Union(a, b));
        if (!detail.IsEmpty) box = SKRect.Union(box, detail.TightBounds);
        var k = Math.Min(rect.Width / box.Width, rect.Height / box.Height);
        var m = SKMatrix.CreateScaleTranslation((float)k, (float)k, (float)(rect.MidX - k * box.MidX), (float)(rect.MidY - k * box.MidY));
        var shapes = pieces.Select(p => { var q = new SKPath(p); q.Transform(m); return q; }).ToList();
        var lines = new SKPath(detail);
        lines.Transform(m);
        var bounds = shapes.Select(s => s.TightBounds).Aggregate((a, b) => SKRect.Union(a, b));

        using var layer = new SKPaint { Color = SKColors.White.Alpha(alpha) };
        c.SaveLayer(layer);

        // Rim: every piece stroked dark; the body painted next covers the strokes inside the union.
        P.ShadowLayer(c, -1.5, 5, Col.White(0, 0.55));
        foreach (var shape in shapes) P.Stroke(c, shape, Col.White(0.04, 0.92), rim * 2);
        c.Restore();

        // Body: each piece filled on its own, so overlapping pieces never cancel into holes.
        c.SaveLayer();
        foreach (var shape in shapes) P.Fill(c, shape, SKColors.White);
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, bounds.Bottom), new SKPoint(0, bounds.Top),
                   new[] { Col.White(1), Col.White(0.93), Col.White(0.72) }, new[] { 0f, 0.45f, 1f }, SKShaderTileMode.Clamp))
        using (var shade = new SKPaint { Shader = shader, BlendMode = SKBlendMode.SrcATop })
            c.DrawRect(bounds, shade);
        using (var detailPaint = new SKPaint
               {
                   IsAntialias = true, Style = SKPaintStyle.Stroke, Color = Col.White(0.16, 0.8), StrokeWidth = (float)Math.Max(0.8, rim * 0.55),
                   StrokeCap = SKStrokeCap.Butt, StrokeJoin = SKStrokeJoin.Miter, BlendMode = SKBlendMode.SrcATop,
               })
            c.DrawPath(lines, detailPaint);
        c.Restore();

        c.Restore();
        foreach (var s in shapes) s.Dispose();
        lines.Dispose();
    }

    // MARK: - Shapes

    sealed class Pen
    {
        public readonly List<SKPath> Shapes = new();
        public readonly SKPath Detail = new();

        public void add(SKPath path) => Shapes.Add(path);

        public void rect(double x, double y, double w, double h, double r = 0) => add(P.Rect(x, y, w, h, r));

        public void poly(params (double, double)[] points) => add(P.Poly(points));

        public void circle(double x, double y, double r) => add(P.Oval(x, y, r, r));

        public void ellipse(double x, double y, double rx, double ry) => add(P.Oval(x, y, rx, ry));

        /// A ring (the stroke outline keeps its hole when filled).
        public void ring(double x, double y, double r, double width) =>
            add(P.Stroked(P.Oval(x, y, r, r), width, SKStrokeCap.Round));

        /// A thick stroked arc, e.g. a trigger guard. Angles in degrees, counter-clockwise from +x.
        public void arc(double x, double y, double r, double a0, double a1, double width)
        {
            var p = new SKPath();
            FormatWheel.P.Arc(p, x, y, r, a0 * Math.PI / 180, a1 * Math.PI / 180, clockwise: false);
            add(FormatWheel.P.Stroked(p, width, SKStrokeCap.Round));
        }

        public void bar(double width, params (double, double)[] points)
        {
            var p = new SKPath();
            p.MoveTo((float)points[0].Item1, (float)points[0].Item2);
            foreach (var (x, y) in points.Skip(1)) p.LineTo((float)x, (float)y);
            add(FormatWheel.P.Stroked(p, width, SKStrokeCap.Round));
        }

        public void line(params (double, double)[] points)
        {
            Detail.MoveTo((float)points[0].Item1, (float)points[0].Item2);
            foreach (var (x, y) in points.Skip(1)) Detail.LineTo((float)x, (float)y);
        }

        public void ticks(double x0, double x1, double step, double y0, double y1)
        {
            for (var x = x0; x <= x1 + 1e-9; x += step) line((x, y0), (x, y1));
        }
    }

    static void Sketch(Weapon weapon, Pen p)
    {
        switch (weapon)
        {
            case Weapon.Pistol:
            case Weapon.SilencedPistol:
                p.rect(18, 30, 82, 13, r: 2);
                p.rect(20, 22, 74, 9, r: 2);
                p.poly((22, 25), (42, 25), (35, 2), (17, 0), (12, 4));
                p.arc(50, 22, 7, 180, 360, width: 3);
                p.rect(98, 33, 7, 7, r: 1);
                p.line((20, 30.5), (96, 30.5));
                p.ticks(24, 34, step: 3.4, y0: 33, y1: 41);
                p.line((19, 14), (34, 16));
                if (weapon == Weapon.SilencedPistol)
                {
                    p.rect(104, 31, 46, 11, r: 4);
                    p.ticks(116, 140, step: 8, y0: 32.5, y1: 40.5);
                }
                break;
    
            case Weapon.MicroSMG:
                p.rect(14, 26, 70, 16, r: 3);
                p.rect(84, 31, 18, 6, r: 1);
                p.poly((42, 27), (56, 27), (54, 0), (44, 0));
                p.arc(64, 23, 6, 180, 360, width: 3);
                p.rect(0, 31, 16, 4);
                p.rect(0, 28, 4, 12, r: 1.5);
                p.circle(30, 44, 3);
                p.line((16, 34), (82, 34));
                p.ticks(46, 52, step: 3, y0: 4, y1: 22);
                break;
    
            case Weapon.Smg:
                p.rect(26, 26, 72, 15, r: 3);
                p.rect(98, 30, 20, 8, r: 2);
                p.rect(116, 32, 8, 4);
                p.poly((66, 27), (77, 27), (74, 2), (62, 5));
                p.poly((37, 27), (48, 27), (44, 6), (33, 7));
                p.arc(55, 23, 5, 180, 360, width: 2.6);
                p.rect(0, 27, 27, 5);
                p.rect(0, 35, 27, 4);
                p.rect(0, 27, 5, 12, r: 1.5);
                p.ticks(101, 113, step: 4, y0: 31, y1: 37);
                p.line((28, 33.5), (96, 33.5));
                break;
    
            case Weapon.Rifle:
                p.poly((0, 20), (28, 25), (28, 40), (4, 40), (0, 35));
                p.rect(28, 24, 58, 16, r: 2);
                p.rect(38, 40, 36, 4, r: 1);
                p.poly((58, 25), (69, 25), (70, 4), (59, 1));
                p.poly((35, 25), (46, 25), (42, 6), (31, 8));
                p.rect(86, 26, 36, 12, r: 3);
                p.rect(122, 30.5, 24, 4);
                p.rect(141, 29, 7, 7, r: 1);
                p.rect(112, 38, 4, 8);
                p.arc(50, 21, 5, 180, 360, width: 2.6);
                p.ticks(90, 118, step: 5.5, y0: 28.5, y1: 35.5);
                p.line((30, 32), (84, 32));
                p.ticks(41, 71, step: 5, y0: 40.5, y1: 43.5);
                break;
    
            case Weapon.Sniper:
                p.poly((0, 14), (32, 22), (32, 36), (10, 38), (0, 34));
                p.rect(32, 24, 44, 12, r: 2);
                p.rect(76, 28, 96, 5);
                p.rect(168, 26.5, 9, 8, r: 1);
                p.rect(40, 42, 42, 7, r: 3);
                p.poly((31, 40), (40, 42), (40, 49), (31, 51));
                p.poly((82, 42), (93, 39.5), (93, 51.5), (82, 49));
                p.rect(50, 36, 4, 7);
                p.rect(68, 36, 4, 7);
                p.poly((36, 24), (46, 24), (42, 8), (32, 10));
                p.rect(52, 18, 8, 7);
                p.bar(3, (140, 28), (131, 5));
                p.bar(3, (140, 28), (149, 5));
                p.bar(2.4, (64, 24), (67, 19));
                p.circle(67.5, 18.5, 3);
                p.line((34, 30), (74, 30));
                p.line((10, 30), (24, 28));
                break;
    
            case Weapon.Shotgun:
                p.poly((0, 14), (34, 22), (34, 36), (6, 36), (0, 32));
                p.rect(34, 22, 34, 14, r: 2);
                p.rect(68, 30, 92, 5.5);
                p.rect(68, 23, 78, 6, r: 2);
                p.rect(92, 19, 30, 13, r: 4);
                p.poly((40, 23), (50, 23), (46, 6), (36, 8));
                p.arc(57, 19, 5, 180, 360, width: 2.6);
                p.ticks(96, 118, step: 4, y0: 21, y1: 30);
                p.line((36, 29), (66, 29));
                break;
    
            case Weapon.Rpg:
                p.rect(8, 22, 120, 13, r: 5);
                p.poly((0, 19), (11, 22), (11, 35), (0, 38));
                p.poly((126, 24), (140, 13), (168, 28.5), (140, 44), (126, 33));
                p.poly((55, 23), (64, 23), (62, 0), (53, 0));
                p.poly((84, 23), (92, 23), (90, 6), (82, 6));
                p.rect(66, 34, 10, 9, r: 1);
                p.line((30, 22.5), (30, 34.5));
                p.line((110, 22.5), (110, 34.5));
                p.line((140, 16), (140, 41));
                break;
    
            case Weapon.Minigun:
                p.rect(14, 12, 46, 34, r: 9);
                p.rect(60, 17, 92, 5);
                p.rect(60, 26.5, 92, 5);
                p.rect(60, 36, 92, 5);
                p.rect(62, 14, 7, 30, r: 2);
                p.rect(104, 14, 6, 30, r: 2);
                p.rect(146, 14, 7, 30, r: 2);
                p.rect(0, 24, 15, 10, r: 3);
                p.arc(37, 45, 12, 0, 180, width: 5);
                p.line((22, 20), (52, 20));
                p.line((22, 38), (52, 38));
                break;
    
            case Weapon.Grenade:
                p.ellipse(40, 24, 18, 22);
                p.rect(33, 44, 14, 8, r: 2);
                p.poly((46, 49), (61, 47), (60, 18), (56, 18), (55, 43), (46, 45));
                p.ring(27, 55, 6.5, width: 3);
                p.line((25, 14), (55, 14));
                p.line((22.5, 24), (57.5, 24));
                p.line((25, 34), (55, 34));
                p.line((32, 4), (32, 44));
                p.line((48, 4), (48, 44));
                break;
    
            case Weapon.StickyBomb:
                p.rect(6, 6, 96, 32, r: 6);
                p.rect(36, 37, 32, 9, r: 2);
                p.bar(2.6, (62, 45), (78, 64));
                p.circle(79, 65, 3);
                p.line((26, 6), (26, 38));
                p.line((82, 6), (82, 38));
                p.line((40, 41.5), (52, 41.5));
                break;
    
            case Weapon.Molotov:
                p.rect(18, 0, 46, 44, r: 12);
                p.poly((22, 42), (60, 42), (50, 56), (32, 56));
                p.rect(35, 54, 12, 16, r: 2);
                p.rect(33, 68, 16, 6, r: 2);
                var flame = new SKPath();
                flame.MoveTo(30f, 74f);
                flame.CubicTo(22f, 86f, 30f, 98f, 40f, 108f);
                flame.CubicTo(42f, 102f, 44f, 96f, 46f, 92f);
                flame.CubicTo(48f, 95f, 51f, 97f, 52f, 100f);
                flame.CubicTo(60f, 90f, 58f, 80f, 52f, 74f);
                flame.Close();
                p.add(flame);
                p.line((20, 24), (62, 24));
                p.line((40, 78), (42, 94));
                break;
    
            case Weapon.Knife:
                p.rect(0, 20, 34, 13, r: 5);
                p.rect(34, 12, 6, 29, r: 2);
                p.poly((40, 20), (110, 22), (132, 30), (112, 35.5), (40, 35.5));
                p.line((44, 26), (112, 27));
                p.ticks(7, 27, step: 6.5, y0: 22, y1: 31);
                break;
    
            case Weapon.Bat:
                p.poly((5, 22.5), (118, 17), (128, 21), (131, 27.5), (128, 34), (118, 38), (5, 30.5));
                p.circle(4, 26.5, 6);
                p.line((22, 22), (22, 31));
                p.line((30, 21.6), (30, 31.4));
                break;
    
            case Weapon.Wrench:
                p.rect(22, 21, 88, 10, r: 4);
                p.poly((104, 16), (124, 9), (138, 17), (122, 22), (122, 30), (138, 35), (124, 43), (104, 36));
                p.ring(14, 26, 9, width: 6);
                p.line((36, 26), (96, 26));
                break;
    
            case Weapon.Flashlight:
                p.rect(0, 18, 86, 15, r: 6);
                p.poly((86, 16), (110, 10), (110, 41), (86, 35));
                p.rect(109, 9, 6, 33, r: 2);
                p.rect(40, 32, 12, 5, r: 2);
                p.ticks(8, 30, step: 5.5, y0: 20, y1: 31);
                break;
    
            case Weapon.SprayCan:
                p.rect(30, 0, 34, 48, r: 6);
                p.rect(34, 47, 26, 9, r: 3);
                p.rect(41, 55, 12, 6, r: 2);
                p.rect(52, 57, 9, 3);
                p.circle(69, 60, 2.2);
                p.circle(76, 63, 1.7);
                p.circle(81, 57.5, 1.9);
                p.circle(87, 62, 1.3);
                p.circle(74, 54.5, 1.5);
                p.line((30, 14), (64, 14));
                p.line((30, 34), (64, 34));
                break;
    
            case Weapon.Knuckles:
                foreach (var x in new double[] { 18, 38, 58, 78 }) p.ring(x, 31, 8.5, width: 5);
                p.rect(8, 4, 82, 16, r: 8);
                p.line((16, 12), (82, 12));
                break;
    
            case Weapon.JerryCan:
                p.rect(6, 0, 70, 60, r: 6);
                p.rect(12, 59, 34, 10, r: 3);
                p.poly((55, 59), (64, 59), (73, 73), (66, 76));
                p.line((12, 6), (70, 54));
                p.line((12, 54), (70, 6));
                break;
        }
    }
}
