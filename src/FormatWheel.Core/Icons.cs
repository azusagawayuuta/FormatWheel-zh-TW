using SkiaSharp;

namespace FormatWheel;

public static class Icons
{
    /// Tray glyph: a little eight-slot wheel with the top slot lit, drawn in `color` on transparent.
    public static void Tray(SKCanvas c, double side, SKColor color)
    {
        c.Save();
        c.Scale((float)(side / 18));
        var ctr = new SKPoint(9, 9);
        var step = Math.PI / 4;
        for (int i = 0; i < 8; i++)
        {
            var t = i * step;
            using var sector = Geo.Sector(ctr, 4.3, 8.3, t - step / 2 + 0.1, t + step / 2 - 0.1);
            P.Fill(c, sector, color.Alpha(i == 0 ? 1 : 0.5));
        }
        c.Restore();
    }

    /// App icon artwork (y-up canvas of `side` points).
    public static void App(SKCanvas c, double side)
    {
        var s = side / 1024;
        var rect = SKRect.Create(0, 0, (float)side, (float)side);
        var tile = rect;
        tile.Inflate((float)(-100 * s), (float)(-100 * s));
        using var shape = new SKPath();
        shape.AddRoundRect(tile, (float)(185 * s), (float)(185 * s));
        c.Save();
        P.ShadowLayer(c, -10 * s, 28 * s, Col.White(0, 0.45));
        P.Fill(c, shape, Col.White(0.1));
        c.Restore();
        c.Restore();

        c.Save();
        c.ClipPath(shape, antialias: true);
        using (var bg = SKShader.CreateLinearGradient(new SKPoint(tile.Left, tile.Bottom), new SKPoint(tile.Right, tile.Top),
                   new[] { Col.Rgb(0.97, 0.52, 0.30), Col.Rgb(0.62, 0.22, 0.45), Col.Rgb(0.12, 0.10, 0.22) }, new[] { 0f, 0.5f, 1f }, SKShaderTileMode.Clamp))
        using (var p = new SKPaint { Shader = bg })
            c.DrawRect(tile, p);
        using (var p = new SKPaint { Color = Col.White(0, 0.35) })
            c.DrawRect(tile, p);

        var ctr = new SKPoint(rect.MidX, rect.MidY);
        double R = 330 * s, r = 198 * s, step = Math.PI / 4;
        for (int i = 0; i < 8; i++)
        {
            var t = i * step;
            using var sector = Geo.Sector(ctr, r, R, t - step / 2, t + step / 2);
            c.Save();
            c.ClipPath(sector, antialias: true);
            if (i == 0)
            {
                using var lit = SKShader.CreateTwoPointConicalGradient(ctr, (float)r, ctr, (float)R,
                    new[] { Col.Rgb(0.75, 0.85, 1, 0.85), Col.Rgb(0.20, 0.50, 0.90) }, null, SKShaderTileMode.Decal);
                using var p = new SKPaint { Shader = lit };
                c.DrawRect(rect, p);
            }
            else
            {
                using var p = new SKPaint { Color = Col.White(0.16, 0.82) };
                c.DrawRect(rect, p);
            }
            c.Restore();
        }
        using (var arc = Geo.Arc(ctr, R - 11 * s, -step / 2 + 0.01, step / 2 - 0.01))
            P.Stroke(c, arc, Col.Rgb(0.20, 0.50, 0.90), 22 * s, SKStrokeCap.Butt, SKStrokeJoin.Miter);
        using (var dividers = new SKPath())
        {
            for (int i = 0; i < 8; i++)
            {
                var t = i * step + step / 2;
                dividers.MoveTo(Geo.Point(ctr, r, t));
                dividers.LineTo(Geo.Point(ctr, R, t));
            }
            P.Stroke(c, dividers, Col.White(1, 0.85), 7 * s, SKStrokeCap.Butt, SKStrokeJoin.Miter);
        }
        c.Restore();

        Draw.Text(c, "⇧", new TextStyle(Fonts.Badge(150 * s)) { Outline = 9 * s, Shadow = 0 }, P.Pt(ctr.X, ctr.Y - 6 * s));
        var names = new[] { "PNG", "JPG", "MP4", "PDF" };
        for (int i = 0; i < names.Length; i++)
            Draw.Text(c, names[i], new TextStyle(Fonts.Badge(64 * s)) { Outline = 7 * s, Shadow = 0 }, Geo.Point(ctr, (r + R) / 2, i * 2 * step));
    }

    public static byte[] AppPng(int pixels) => Render(pixels, c => App(c, pixels));

    public static byte[] TrayPng(int pixels, SKColor color) => Render(pixels, c => Tray(c, pixels, color));

    static byte[] Render(int pixels, Action<SKCanvas> draw)
    {
        using var bmp = new SKBitmap(pixels, pixels, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            Snapshot.YUp(c, pixels);
            draw(c);
        }
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// A Windows .ico holding PNG frames at the usual sizes.
    public static byte[] AppIco()
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var frames = sizes.Select(AppPng).ToList();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write(frames[i].Length);
            w.Write(offset);
            offset += frames[i].Length;
        }
        foreach (var f in frames) w.Write(f);
        w.Flush();
        return ms.ToArray();
    }
}
