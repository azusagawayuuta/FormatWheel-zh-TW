using SkiaSharp;

namespace FormatWheel;

/// Offscreen renders for checking the look (contact sheets, wheel, banners) without a real drag.
public static class Snapshot
{
    /// Renders at `scale`× into a PNG; `draw` works in points, y up.
    public static void Png(string path, double width, double height, Action<SKCanvas> draw, double scale = 2)
    {
        using var bitmap = new SKBitmap((int)(width * scale), (int)(height * scale), SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale((float)scale);
            YUp(canvas, height);
            draw(canvas);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
    }

    /// Flips the canvas so (0,0) is bottom-left, like AppKit.
    public static void YUp(SKCanvas canvas, double height)
    {
        canvas.Translate(0, (float)height);
        canvas.Scale(1, -1);
    }

    public static void FillAll(SKCanvas c, double w, double h, SKColor color)
    {
        using var paint = new SKPaint { Color = color };
        c.DrawRect(0, 0, (float)w, (float)h, paint);
    }

    public static readonly (string Label, string Id)[] GlyphSamples =
    {
        ("PNG", "img.to.png"), ("JPG", "img.to.jpg"), ("HEIC", "img.to.heic"), ("WEBP", "img.to.webp"), ("AVIF", "img.to.avif"), ("GIF", "img.to.gif"), ("TIFF", "img.to.tiff"), ("PDF", "img.to.pdf"),
        ("長圖", "pdf.to.long"), ("DOCX", "doc.to.docx"), ("TXT", "doc.to.txt"), ("MD", "doc.to.md"), ("RTF", "doc.to.rtf"), ("HTML", "doc.to.html"), ("ODT", "doc.to.odt"), ("MP4", "vid.to.mp4"),
        ("MOV", "vid.to.mov"), ("HEVC", "vid.to.hevc"), ("WEBM", "vid.to.webm"), ("影片GIF", "vid.to.gif"), ("MP3", "aud.to.mp3"), ("M4A", "aud.to.m4a"), ("WAV", "aud.to.wav"), ("FLAC", "aud.to.flac"),
        ("OPUS", "aud.to.opus"), ("ALAC", "aud.to.alac"), ("鈴聲", "aud.to.m4r"), ("壓縮", "img.compress"), ("縮小", "img.half"), ("摳圖", "img.cutout"), ("識字", "img.ocr"), ("黑白", "img.mono"),
        ("旋轉", "img.rotate"), ("去隱私", "img.strip"), ("加背景", "img.backdrop"), ("拆頁", "pdf.split"), ("合併", "pdf.merge"), ("靜音", "vid.mute"), ("720P", "vid.720p"), ("封面", "vid.cover"),
        ("加速", "vid.fast"), ("慢放", "vid.slow"), ("單聲道", "aud.mono"), ("響度", "aud.loud"), ("字數", "doc.count"), ("複製全文", "doc.copy"), ("ZIP", "gen.zip"), ("路徑", "gen.path"),
        ("檔名", "gen.name"), ("SHA", "gen.sha"),
    };

    /// Contact sheet of the format icons (same layout as the Mac app's --glyphs).
    public static void Glyphs(string path)
    {
        var items = GlyphSamples;
        var rows = (items.Length + 7) / 8;
        double w = 1200, h = rows * 150;
        Png(path, w, h, c =>
        {
            FillAll(c, w, h, Col.White(0.3));
            for (int i = 0; i < items.Length; i++)
            {
                int col = i % 8, row = i / 8;
                double ox = col * 150, oy = h - (row + 1) * 150;
                Glyph.Of(items[i].Id).Draw(c, SKRect.Create((float)ox + 30, (float)oy + 40, 90, 90));
                Draw.Text(c, items[i].Label, new TextStyle(Fonts.Hud(17, HudWeight.Demi)), P.Pt(ox + 75, oy + 20));
            }
        });
    }

    /// Contact sheet of every weapon silhouette (same layout as the Mac app's --weapons).
    public static void Weapons(string path)
    {
        var all = Enum.GetValues<Weapon>();
        int columns = 5;
        double cw = 300, ch = 170;
        var rows = (all.Length + columns - 1) / columns;
        double w = cw * columns, h = ch * rows;
        Png(path, w, h, c =>
        {
            FillAll(c, w, h, Col.White(0.32));
            for (int i = 0; i < all.Length; i++)
            {
                int col = i % columns, row = i / columns;
                double ox = col * cw, oy = h - (row + 1) * ch;
                all[i].Draw(c, SKRect.Create((float)ox + 30, (float)oy + 50, (float)cw - 60, 90), 2.4);
                Draw.Text(c, $"{all[i].Title()} · {all[i].RawName()}", new TextStyle(Fonts.Hud(18, HudWeight.Demi)), P.Pt(ox + cw / 2, oy + 24));
            }
        });
    }

    /// The desktop picture behind the overlay: the image scaled to fill, or the Mac snapshot's stand-in gradient.
    public static void Backdrop(SKCanvas c, double w, double h, string? image, bool blur)
    {
        if (image != null && File.Exists(image))
        {
            using var bmp = SKBitmap.Decode(image);
            var k = Math.Max(w / bmp.Width, h / bmp.Height);
            var dw = bmp.Width * k; var dh = bmp.Height * k;
            var dest = SKRect.Create((float)((w - dw) / 2), (float)((h - dh) / 2), (float)dw, (float)dh);
            c.Save();
            c.Translate(0, (float)h);
            c.Scale(1, -1); // images are y-down
            using var paint = new SKPaint();
            if (blur)
            {
                // Approximates the live blur: Gaussian, a little desaturated and darker.
                float s = 0.75f, b = -0.06f;
                float[] m =
                {
                    0.2126f * (1 - s) + s, 0.7152f * (1 - s), 0.0722f * (1 - s), 0, b,
                    0.2126f * (1 - s), 0.7152f * (1 - s) + s, 0.0722f * (1 - s), 0, b,
                    0.2126f * (1 - s), 0.7152f * (1 - s), 0.0722f * (1 - s) + s, 0, b,
                    0, 0, 0, 1, 0,
                };
                paint.ImageFilter = SKImageFilter.CreateColorFilter(SKColorFilter.CreateColorMatrix(m),
                    SKImageFilter.CreateBlur(15, 15, SKShaderTileMode.Clamp));
            }
            c.DrawBitmap(bmp, dest, paint);
            c.Restore();
            return;
        }
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint((float)w, (float)h),
            new[] { Col.Rgb(1, 0.584, 0), Col.Rgb(1, 0.176, 0.333), Col.Rgb(0.686, 0.322, 0.871) }, new[] { 0f, 0.5f, 1f }, SKShaderTileMode.Clamp);
        using var g = new SKPaint { Shader = shader };
        c.DrawRect(0, 0, (float)w, (float)h, g);
    }

    public static void Wheel(string path, IReadOnlyList<string> files, int? hover, int page, string? background, Wanted wanted,
                             SKPoint? center = null, double width = 1512, double height = 982)
    {
        var content = new OverlayContent();
        var context = Catalog.Context(files);
        page = Math.Min(page, context.Pages.Count - 1);
        var size = new SKSize((float)width, (float)height);
        content.Arrange(size, center ?? new SKPoint(size.Width / 2, size.Height / 2), Settings.Shared.WheelSize.Radius(), 37, context.StatLabels.Length);
        content.SetAccent(Theme.Accent);
        content.Apply(context, page, hover);
        var option = hover is { } h && h < context.Pages[page].Slots.Length ? context.Pages[page].Slots[h] : null;
        if (option != null) content.Wheel.Glow[hover!.Value] = option.Enabled ? 1 : 0.35;
        content.Stats.Shown = content.Stats.Target.ToArray();
        content.Wanted.Show(wanted);
        content.Wanted.Appear = 1;
        content.Wanted.Phase = 0.1;
        if (option != null && option.Id.EndsWith(".strip"))
        {
            content.Wanted.Evading = true;
            content.Wanted.Caption = "鬆手 = 甩掉警察";
        }
        Png(path, width, height, c =>
        {
            Backdrop(c, width, height, background, blur: true);
            content.DrawAll(c);
        });
    }

    public static void Banner(string path, bool passed, string title, string detail, string? background, double width = 1512, double height = 982)
    {
        var band = SKRect.Create(0, (float)(height / 2 - BannerView.BandHeight / 2 + 40), (float)width, (float)BannerView.BandHeight);
        var banner = new BannerView { Frame = passed ? band : SKRect.Create(0, 0, (float)width, (float)height), FullScreen = !passed, Progress = 1 };
        banner.Configure(passed, title, detail);
        Png(path, width, height, c =>
        {
            Backdrop(c, width, height, background, blur: false);
            c.Save();
            c.Translate(banner.Frame.Left, banner.Frame.Top);
            banner.Draw(c);
            c.Restore();
        });
    }

    public static void Busy(string path, string text)
    {
        var view = new BusyView { Frame = SKRect.Create(0, 0, BusyView.PanelSize.Width, BusyView.PanelSize.Height), Text = text, Angle = 1 };
        Png(path, 600, 80, c =>
        {
            FillAll(c, 600, 80, Col.Rgb(0.45, 0.5, 0.55));
            c.Translate(60, 18);
            view.Draw(c);
        });
    }
}
