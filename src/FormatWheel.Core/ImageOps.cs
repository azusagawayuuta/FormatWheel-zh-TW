using ImageMagick;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace FormatWheel;

public static class ImageOps
{
    static readonly HashSet<string> Writers = new() { "png", "jpg", "heic", "tiff", "gif", "bmp", "webp" };

    // MARK: - Reading and writing

    /// Decodes the primary image with its EXIF orientation already applied.
    public static MagickImage Load(string path)
    {
        try
        {
            var image = new MagickImage(path);
            image.AutoOrient();
            return image;
        }
        catch (MagickException)
        {
            throw new FWError("打不開這張圖片");
        }
    }

    public static MagickImage FromSkia(SKBitmap bitmap)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new MagickImage(data.ToArray());
    }

    public static SKBitmap ToSkia(MagickImage image)
    {
        using var clone = (MagickImage)image.Clone();
        clone.ColorSpace = ColorSpace.sRGB;
        var bytes = clone.ToByteArray(MagickFormat.Png32);
        return SKBitmap.Decode(bytes) ?? throw new FWError("圖片解碼失敗");
    }

    /// Metadata worth keeping across a conversion; orientation is reset because pixels are already upright.
    public static void CarryOver(MagickImage image)
    {
        image.Orientation = OrientationType.TopLeft;
        image.RemoveProfile("xmp");
        image.RemoveProfile("8bim");
    }

    public static int? LossyQuality(string fmt) => fmt switch
    {
        "jpg" => 90,
        "heic" => 82,
        "webp" => 84,
        "avif" => 62,
        _ => null,
    };

    /// The format to write when a tool keeps "the same" format as the source.
    public static string SameFormat(string path)
    {
        var ext = Catalog.CanonicalExt(Out.Ext(path));
        return ext switch
        {
            "jpg" or "png" or "heic" or "tiff" or "gif" or "bmp" or "webp" => ext,
            "avif" => Shell.Ffmpeg != null ? "avif" : "png",
            _ => "png",
        };
    }

    public static async Task Write(MagickImage image, string path, string fmt, int? quality = null, bool keepMeta = false)
    {
        switch (fmt)
        {
            case "avif":
                await WriteAvif(image, path, quality ?? 62);
                return;
            case "pdf":
                PdfMaker.Write(new[] { image }, path);
                return;
        }
        if (!Writers.Contains(fmt)) throw new FWError($"不支持寫入 {fmt.ToUpperInvariant()}");
        using var copy = (MagickImage)image.Clone();
        if (!keepMeta) copy.Strip();
        if (fmt is "jpg" or "bmp") Flatten(copy);
        if (quality is int q) copy.Quality = (uint)q;
        switch (fmt)
        {
            case "png": copy.Format = MagickFormat.Png; break;
            case "jpg": copy.Format = MagickFormat.Jpeg; break;
            case "gif": copy.Format = MagickFormat.Gif; break;
            case "bmp": copy.Format = MagickFormat.Bmp3; break;
            case "webp": copy.Format = MagickFormat.WebP; break;
            case "tiff":
                copy.Format = MagickFormat.Tiff;
                copy.Settings.Compression = CompressionMethod.LZW;
                break;
            case "heic":
                await WriteHeic(copy, path);
                return;
        }
        try
        {
            await copy.WriteAsync(path);
        }
        catch (MagickException e)
        {
            Out.TryDelete(path);
            throw new FWError($"寫入 {fmt.ToUpperInvariant()} 失敗：{e.Message}");
        }
    }

    /// HEIC needs an HEVC encoder: Magick.NET's libheif when it has one, otherwise ffmpeg (HEVC in a HEIF box is not something
    /// ffmpeg can mux), otherwise Windows' own HEIF encoder through the host.
    static async Task WriteHeic(MagickImage image, string path)
    {
        if (MagickFormatInfo.Create(MagickFormat.Heic)?.SupportsWriting == true)
        {
            try
            {
                image.Format = MagickFormat.Heic;
                await image.WriteAsync(path);
                if (Fmt.Size(path) > 0) return;
            }
            catch (MagickException) { Out.TryDelete(path); }
        }
        if (Platform.EncodeHeic is { } encode)
        {
            using var png = (MagickImage)image.Clone();
            await encode(png.ToByteArray(MagickFormat.Png), path, (int)(image.Quality == 0 ? 82 : image.Quality));
            return;
        }
        throw new FWError("這台電腦沒有 HEIC 編碼器：請從 Microsoft Store 安裝「HEIF 影像延伸模組」和「HEVC 影片延伸模組」");
    }

    static async Task WriteAvif(MagickImage image, string path, int quality)
    {
        var ffmpeg = Shell.Ffmpeg ?? throw new FWError(Shell.InstallHint("ffmpeg"));
        var tmp = Out.TempDir();
        try
        {
            var input = Path.Combine(tmp, "in.png");
            using (var copy = (MagickImage)image.Clone())
            {
                // AV1 here is 4:2:0 without alpha, so flatten transparent images onto white first.
                if (HasAlpha(copy)) Flatten(copy);
                copy.Strip();
                await copy.WriteAsync(input, MagickFormat.Png);
            }
            var crf = (int)Math.Round(52 - quality / 100.0 * 34);
            try
            {
                await Shell.Run(ffmpeg, new[] { "-hide_banner", "-nostdin", "-loglevel", "error", "-y", "-i", input,
                    "-frames:v", "1", "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2,format=yuv420p",
                    "-c:v", "libsvtav1", "-crf", crf.ToString(), "-preset", "6", "-f", "avif", path });
            }
            catch
            {
                Out.TryDelete(path);
                throw;
            }
        }
        finally { Out.TryDelete(tmp); }
    }

    // MARK: - Pixel helpers

    public static bool HasAlpha(MagickImage image)
    {
        if (!image.HasAlpha) return false;
        try
        {
            var stats = image.Statistics().GetChannel(PixelChannel.Alpha);
            return stats == null || stats.Minimum < 250 * (Quantum.Max / 255.0);
        }
        catch { return true; }
    }

    public static void Flatten(MagickImage image)
    {
        if (!image.HasAlpha) return;
        image.BackgroundColor = MagickColors.White;
        image.Alpha(AlphaOption.Remove);
        image.Alpha(AlphaOption.Off);
    }

    public static void Resize(MagickImage image, double scale)
    {
        var w = (uint)Math.Max(1, Math.Round(image.Width * scale));
        var h = (uint)Math.Max(1, Math.Round(image.Height * scale));
        image.FilterType = FilterType.Lanczos;
        image.Resize(new MagickGeometry(w, h) { IgnoreAspectRatio = true });
    }

    // MARK: - Actions

    public static Task<OpResult> Convert(string path, string fmt) => Task.Run(async () =>
    {
        using var image = Load(path);
        CarryOver(image);
        var output = Out.Url(path, fmt);
        await Write(image, output, fmt, LossyQuality(fmt), keepMeta: true);
        return new OpResult(output);
    });

    public static Task<OpResult> Compress(string path) => Task.Run(async () =>
    {
        using var image = Load(path);
        var longSide = Math.Max(image.Width, image.Height);
        if (longSide > 4096) Resize(image, 4096.0 / longSide);
        var source = SameFormat(path);
        string fmt;
        int? quality;
        switch (source)
        {
            case "jpg": fmt = "jpg"; quality = 70; break;
            case "heic": fmt = "heic"; quality = 55; break;
            case "webp": fmt = "webp"; quality = 70; break;
            case "avif": fmt = "avif"; quality = 45; break;
            default:
                if (!HasAlpha(image)) { fmt = "jpg"; quality = 78; }
                else { fmt = "webp"; quality = 78; }
                break;
        }
        var output = Out.Url(path, fmt, "壓縮");
        await Write(image, output, fmt, quality);
        return ShrinkResult(path, output);
    });

    public static OpResult ShrinkResult(string source, string output)
    {
        long before = Fmt.Size(source), after = Fmt.Size(output);
        if (after >= before)
        {
            Out.TryDelete(output);
            throw new FWError("已經很小了，壓不動了");
        }
        var saved = (int)((1 - (double)after / Math.Max(before, 1)) * 100);
        return new OpResult(output, $"體積 -{saved}%");
    }

    public static Task<OpResult> Half(string path) => Task.Run(async () =>
    {
        using var image = Load(path);
        CarryOver(image);
        var fmt = SameFormat(path);
        var output = Out.Url(path, fmt, "縮小");
        Resize(image, 0.5);
        await Write(image, output, fmt, LossyQuality(fmt), keepMeta: true);
        return new OpResult(output, $"{image.Width}×{image.Height}");
    });

    public static Task<OpResult> Cutout(string path) => Task.Run(async () =>
    {
        using var image = Load(path);
        using var masked = Matting.RemoveBackground(image);
        var output = Out.Url(path, "png", "摳圖");
        await Write(masked, output, "png");
        return new OpResult(output, "背景已去掉");
    });

    public static async Task<string> RecognizeText(MagickImage image)
    {
        var ocr = Platform.RecognizeText ?? throw new FWError("這台電腦不支援識字");
        using var copy = (MagickImage)image.Clone();
        Flatten(copy);
        copy.Strip();
        return await ocr(copy.ToByteArray(MagickFormat.Png));
    }

    public static async Task<OpResult> Ocr(string path)
    {
        using var image = Load(path);
        var text = (await RecognizeText(image)).Trim();
        if (text.Length == 0) throw new FWError("圖裡沒認出文字");
        var output = Out.Url(path, "txt", "文字");
        await File.WriteAllTextAsync(output, text);
        return new OpResult(output, $"認出 {Fmt.Count(text.Length)} 字，已複製", text);
    }

    public static Task<OpResult> Mono(string path) => Task.Run(async () =>
    {
        using var image = Load(path);
        CarryOver(image);
        // CIPhotoEffectMono: luminance with a gentle contrast lift.
        image.Grayscale(PixelIntensityMethod.Rec709Luminance);
        image.SigmoidalContrast(2.2, new Percentage(50));
        image.ColorSpace = ColorSpace.sRGB;
        var fmt = SameFormat(path);
        var output = Out.Url(path, fmt, "黑白");
        await Write(image, output, fmt, LossyQuality(fmt), keepMeta: true);
        return new OpResult(output);
    });

    public static Task<OpResult> Rotate(string path) => Task.Run(async () =>
    {
        using var image = Load(path);
        CarryOver(image);
        image.Rotate(90);
        var fmt = SameFormat(path);
        var output = Out.Url(path, fmt, "旋轉");
        await Write(image, output, fmt, fmt == "jpg" ? 95 : LossyQuality(fmt), keepMeta: true);
        return new OpResult(output);
    });

    /// Removes EXIF/GPS/XMP. JPEG and PNG are rewritten without re-encoding the pixels.
    public static Task<OpResult> Strip(string path) => Task.Run(async () =>
    {
        var note = Privacy.EvadedNote;
        var ext = Out.Ext(path).ToLowerInvariant();
        var bytes = await File.ReadAllBytesAsync(path);
        byte[]? clean = null;
        if (MetadataScrub.IsJpeg(bytes)) clean = MetadataScrub.Jpeg(bytes);
        else if (MetadataScrub.IsPng(bytes)) clean = MetadataScrub.Png(bytes);
        if (clean != null)
        {
            var output = Out.Url(path, ext, "去隱私");
            await File.WriteAllBytesAsync(output, clean);
            return new OpResult(output, note);
        }
        using var image = Load(path);
        var fmt = SameFormat(path);
        var target = Out.Url(path, fmt, "去隱私");
        await Write(image, target, fmt, fmt == "jpg" ? 95 : LossyQuality(fmt));
        return new OpResult(target, note);
    });

    /// Gradient backdrop with padding, rounded corners and a soft shadow.
    public static Task<OpResult> Backdrop(string path) => Task.Run(async () =>
    {
        using var image = Load(path);
        var longSide = Math.Max(image.Width, image.Height);
        if (longSide > 4000) Resize(image, 4000.0 / longSide);
        using var bitmap = ToSkia(image);
        float w = bitmap.Width, h = bitmap.Height;
        var pad = MathF.Round(Math.Max(w, h) * 0.09f);
        int width = (int)(w + pad * 2), height = (int)(h + pad * 2);
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
                            ?? throw new FWError("畫布建立失敗");
        var c = surface.Canvas;
        // Top-left → bottom-right, as on the Mac (whose y axis points up).
        using (var paint = new SKPaint { IsAntialias = true })
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height),
                new[] { Col.Rgb(0.98, 0.35, 0.50), Col.Rgb(0.99, 0.55, 0.36), Col.Rgb(0.99, 0.79, 0.40) },
                new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp);
            c.DrawRect(0, 0, width, height, paint);
        }
        var rect = new SKRect(pad, pad, pad + w, pad + h);
        var corner = Math.Min(w, h) * 0.035f;
        using (var shadow = new SKPaint { IsAntialias = true, Color = SKColors.White })
        {
            shadow.ImageFilter = SKImageFilter.CreateDropShadow(0, pad * 0.12f, pad * 0.45f / 2, pad * 0.45f / 2, Col.White(0, 0.35));
            c.DrawRoundRect(rect, corner, corner, shadow);
        }
        c.Save();
        c.ClipRoundRect(new SKRoundRect(rect, corner, corner), SKClipOperation.Intersect, true);
        using (var p = new SKPaint { IsAntialias = true })
            c.DrawBitmap(bitmap, rect, p);
        c.Restore();
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        var output = Out.Url(path, "png", "加背景");
        await File.WriteAllBytesAsync(output, data.ToArray());
        return new OpResult(output);
    });
}

/// Builds PDFs from images. Opaque images are embedded as JPEG so the PDF stays small.
public static class PdfMaker
{
    public static void Write(IEnumerable<MagickImage> images, string path)
    {
        using var doc = new PdfDocument();
        doc.Info.Creator = "格式輪盤";
        var streams = new List<MemoryStream>();
        try
        {
            foreach (var image in images)
            {
                double w = image.Width, h = image.Height;
                // Keep full resolution but give the page a sensible physical size (long edge ≈ A4).
                var k = 842 / Math.Max(w, h);
                var page = doc.AddPage();
                page.Width = XUnit.FromPoint(w * k);
                page.Height = XUnit.FromPoint(h * k);
                using var copy = (MagickImage)image.Clone();
                copy.Strip();
                copy.ColorSpace = ColorSpace.sRGB;
                var ms = new MemoryStream();
                if (ImageOps.HasAlpha(copy))
                {
                    copy.Write(ms, MagickFormat.Png32);
                }
                else
                {
                    ImageOps.Flatten(copy);
                    copy.Quality = 90;
                    copy.Write(ms, MagickFormat.Jpeg);
                }
                ms.Position = 0;
                streams.Add(ms);
                using var gfx = XGraphics.FromPdfPage(page);
                using var ximg = XImage.FromStream(ms);
                gfx.DrawImage(ximg, 0, 0, w * k, h * k);
            }
            doc.Save(path);
        }
        finally
        {
            foreach (var s in streams) s.Dispose();
        }
    }
}

/// Lossless metadata removal for JPEG and PNG: the compressed pixels are copied untouched.
public static class MetadataScrub
{
    public static bool IsJpeg(byte[] b) => b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8;
    public static bool IsPng(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;

    /// Drops EXIF, XMP, IPTC, comments and maker segments; keeps JFIF, ICC colour and Adobe markers.
    /// The orientation is written back as a one-tag EXIF block so the picture still stands upright.
    public static byte[]? Jpeg(byte[] b)
    {
        var output = new MemoryStream();
        output.Write(b, 0, 2);
        int orientation = 1;
        int i = 2;
        bool wroteOrientation = false;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF) return null;
            byte marker = b[i + 1];
            if (marker == 0xFF) { i++; continue; }
            if (marker == 0xDA) // start of scan: the rest is image data
            {
                if (!wroteOrientation && orientation != 1) WriteOrientation(output, orientation);
                output.Write(b, i, b.Length - i);
                return output.ToArray();
            }
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { output.Write(b, i, 2); i += 2; continue; }
            int len = (b[i + 2] << 8) | b[i + 3];
            if (i + 2 + len > b.Length) return null;
            bool keep;
            if (marker == 0xE1)
            {
                if (len > 8 && b[i + 4] == 'E' && b[i + 5] == 'x' && b[i + 6] == 'i' && b[i + 7] == 'f')
                    orientation = ReadOrientation(b, i + 10, len - 8);
                keep = false;                                          // EXIF / XMP
            }
            else if (marker == 0xE2) keep = IsIcc(b, i + 4);           // keep the ICC profile only
            else if (marker == 0xEE || marker == 0xE0) keep = true;    // Adobe colour transform, JFIF
            else if (marker is >= 0xE3 and <= 0xEF) keep = false;     // maker notes, IPTC (APP13)…
            else keep = marker != 0xFE;                                // drop comments; keep tables, frame header…
            if (keep)
            {
                // Put the orientation right after JFIF/before the frame data.
                if (!wroteOrientation && orientation != 1 && marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    WriteOrientation(output, orientation);
                    wroteOrientation = true;
                }
                output.Write(b, i, 2 + len);
            }
            i += 2 + len;
        }
        return null;
    }

    static bool IsIcc(byte[] b, int at) =>
        at + 11 < b.Length && System.Text.Encoding.ASCII.GetString(b, at, 11) == "ICC_PROFILE";

    static int ReadOrientation(byte[] b, int tiff, int length)
    {
        try
        {
            bool le = b[tiff] == 'I';
            int U16(int p) => le ? b[p] | (b[p + 1] << 8) : (b[p] << 8) | b[p + 1];
            int U32(int p) => le ? b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24) : (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];
            int ifd = tiff + U32(tiff + 4);
            int count = U16(ifd);
            for (int k = 0; k < count; k++)
            {
                int entry = ifd + 2 + k * 12;
                if (entry + 12 > tiff + length) break;
                if (U16(entry) == 0x0112) return Math.Clamp(U16(entry + 8), 1, 8);
            }
        }
        catch { }
        return 1;
    }

    static void WriteOrientation(Stream s, int orientation)
    {
        byte[] tiff =
        {
            (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        };
        var payload = new List<byte> { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 };
        payload.AddRange(tiff);
        int len = payload.Count + 2;
        s.WriteByte(0xFF); s.WriteByte(0xE1); s.WriteByte((byte)(len >> 8)); s.WriteByte((byte)len);
        s.Write(payload.ToArray());
    }

    static readonly HashSet<string> PngDrop = new() { "tEXt", "zTXt", "iTXt", "eXIf", "tIME" };

    public static byte[]? Png(byte[] b)
    {
        var output = new MemoryStream();
        output.Write(b, 0, 8);
        int i = 8;
        while (i + 12 <= b.Length)
        {
            int len = (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
            if (len < 0 || i + 12 + len > b.Length) return null;
            var type = System.Text.Encoding.ASCII.GetString(b, i + 4, 4);
            if (!PngDrop.Contains(type)) output.Write(b, i, 12 + len);
            i += 12 + len;
            if (type == "IEND") return output.ToArray();
        }
        return null;
    }
}
