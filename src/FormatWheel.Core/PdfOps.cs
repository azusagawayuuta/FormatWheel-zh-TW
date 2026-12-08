using System.Text;
using System.Text.RegularExpressions;
using ImageMagick;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using PDFtoImage;
using SkiaSharp;

namespace FormatWheel;

public static class PdfOps
{
    public static PdfDocument Open(string path, PdfDocumentOpenMode mode)
    {
        try
        {
            return PdfReader.Open(path, mode);
        }
        catch (PdfReaderException e) when (e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            throw new FWError("這個 PDF 有密碼保護");
        }
        catch (Exception e) when (e is not FWError)
        {
            if (e.Message.Contains("password", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase))
                throw new FWError("這個 PDF 有密碼保護");
            throw new FWError("打不開這個 PDF");
        }
    }

    /// Page sizes in points as displayed (after /Rotate).
    public static IList<System.Drawing.SizeF> Pages(byte[] pdf)
    {
        try
        {
            var sizes = Conversion.GetPageSizes(pdf);
            if (sizes.Count == 0) throw new FWError("PDF 裡沒有頁面");
            return sizes;
        }
        catch (Exception e) when (e is not FWError)
        {
            if (e.Message.Contains("password", StringComparison.OrdinalIgnoreCase)) throw new FWError("這個 PDF 有密碼保護");
            throw new FWError("打不開這個 PDF");
        }
    }

    public static SKBitmap Render(byte[] pdf, int index, System.Drawing.SizeF size, double scale, bool gray = false)
    {
        var s = scale;
        const double maxPixels = 60_000_000;
        if (size.Width * s * size.Height * s > maxPixels) s = Math.Sqrt(maxPixels / (size.Width * size.Height));
        var options = new RenderOptions
        {
            Dpi = (int)Math.Round(72 * s),
            WithAnnotations = true,
            WithFormFill = true,
            BackgroundColor = SKColors.White,
            Grayscale = gray,
        };
        return Conversion.ToImage(pdf, index, options: options) ?? throw new FWError("頁面渲染失敗");
    }

    public static async Task<OpResult> ToImages(string path, string fmt, ProgressFn progress)
    {
        var pdf = await File.ReadAllBytesAsync(path);
        var sizes = Pages(pdf);
        var count = sizes.Count;
        int? quality = fmt == "jpg" ? 90 : null;
        if (count == 1)
        {
            using var bitmap = Render(pdf, 0, sizes[0], 2);
            using var image = ImageOps.FromSkia(bitmap);
            var single = Out.Url(path, fmt);
            await ImageOps.Write(image, single, fmt, quality);
            return new OpResult(single);
        }
        var folder = Out.Folder(path, fmt.ToUpperInvariant());
        var baseName = Out.BaseName(path);
        var digits = Math.Max(2, count.ToString().Length);
        for (int i = 0; i < count; i++)
        {
            using (var bitmap = await Task.Run(() => Render(pdf, i, sizes[i], 2)))
            using (var image = ImageOps.FromSkia(bitmap))
                await ImageOps.Write(image, Path.Combine(folder, $"{baseName}-{(i + 1).ToString().PadLeft(digits, '0')}.{fmt}"), fmt, quality);
            progress((double)(i + 1) / count);
        }
        return new OpResult(folder, $"{count} 頁 → 資料夾");
    }

    /// Every page stacked into one tall JPG (split into parts past JPEG's height limit).
    public static async Task<OpResult> LongImage(string path, ProgressFn progress)
    {
        var pdf = await File.ReadAllBytesAsync(path);
        var sizes = Pages(pdf);
        var count = Math.Min(sizes.Count, 120);
        const int width = 1242, gap = 16;
        var rendered = new List<SKBitmap>();
        try
        {
            for (int i = 0; i < count; i++)
            {
                var size = sizes[i];
                var bitmap = await Task.Run(() => Render(pdf, i, size, width / size.Width));
                if (bitmap.Width != width)
                {
                    var h = (int)Math.Round(bitmap.Height * (double)width / bitmap.Width);
                    var fitted = bitmap.Resize(new SKImageInfo(width, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
                    bitmap.Dispose();
                    bitmap = fitted;
                }
                rendered.Add(bitmap);
                progress((double)(i + 1) / count * 0.8);
            }
            if (rendered.Count == 0) throw new FWError("頁面渲染失敗");

            var parts = new List<List<SKBitmap>> { new() };
            int height = 0;
            foreach (var image in rendered)
            {
                if (height + image.Height > 60_000 && parts[^1].Count > 0)
                {
                    parts.Add(new());
                    height = 0;
                }
                parts[^1].Add(image);
                height += image.Height + gap;
            }

            var outputs = new List<string>();
            for (int n = 0; n < parts.Count; n++)
            {
                var part = parts[n];
                var total = part.Sum(b => b.Height) + gap * (part.Count - 1);
                using var stitched = new SKBitmap(width, total, SKColorType.Rgba8888, SKAlphaType.Opaque);
                using (var canvas = new SKCanvas(stitched))
                {
                    canvas.Clear(Col.White(0.9));
                    int y = 0;
                    foreach (var image in part)
                    {
                        canvas.DrawBitmap(image, 0, y);
                        y += image.Height + gap;
                    }
                }
                var suffix = parts.Count > 1 ? $"長圖 {n + 1}" : "長圖";
                var output = Out.Url(path, "jpg", suffix);
                using (var magick = ImageOps.FromSkia(stitched))
                    await ImageOps.Write(magick, output, "jpg", 88);
                outputs.Add(output);
            }
            progress(1);
            var skipped = sizes.Count - count;
            return new OpResult
            {
                Outputs = outputs,
                Note = skipped > 0 ? $"只拼了前 {count} 頁" : $"{count} 頁拼成{(outputs.Count > 1 ? $" {outputs.Count} 張" : "一張")}",
            };
        }
        finally
        {
            foreach (var b in rendered) b.Dispose();
        }
    }

    sealed record Line(List<RichRun> Runs, string Plain, double MinX, double MinY, double MaxY, double Width, double Size);

    /// Text with paragraphs rebuilt from the PDF's lines: a new paragraph starts at a font-size change,
    /// a larger-than-usual gap, a list marker, or after a short line that ends a sentence.
    public static RichText Attributed(string path)
    {
        UglyToad.PdfPig.PdfDocument doc;
        try { doc = UglyToad.PdfPig.PdfDocument.Open(path); }
        catch (Exception e)
        {
            if (e.Message.Contains("password", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase))
                throw new FWError("這個 PDF 有密碼保護");
            throw new FWError("打不開這個 PDF");
        }
        using var _ = doc;
        var output = new RichText();
        foreach (var page in doc.GetPages())
        {
            var lines = ReadLines(page);
            if (lines.Count == 0) continue;

            var gaps = new List<double>();
            for (int i = 0; i + 1 < lines.Count; i++)
            {
                var a = lines[i];
                var b = lines[i + 1];
                if (Math.Abs(a.Size - b.Size) < 0.6)
                {
                    var g = a.MinY - b.MaxY;
                    if (g > -1) gaps.Add(g);
                }
            }
            gaps.Sort();
            // Lower quartile: on short pages the median can land on a paragraph gap.
            var usualGap = gaps.Count > 0 ? gaps[gaps.Count / 4] : 0;
            var widest = lines.Max(l => l.Width);

            if (output.Paragraphs.Count > 0) output.Paragraphs.Add(new RichParagraph());
            var paragraph = new RichParagraph();
            for (int n = 0; n < lines.Count; n++)
            {
                var line = lines[n];
                if (n > 0)
                {
                    var previous = lines[n - 1];
                    var gap = previous.MinY - line.MaxY;
                    var height = Math.Max(previous.MaxY - previous.MinY, line.MaxY - line.MinY);
                    var breakHere = Math.Abs(line.Size - previous.Size) > 0.6
                        || gap > usualGap + height * 0.35
                        || gap > height * 0.9
                        || gap < -height * 1.5
                        || IsListItem(line.Plain)
                        || (previous.Width < widest * 0.72 && EndsSentence(previous.Plain));
                    if (breakHere)
                    {
                        output.Paragraphs.Add(paragraph);
                        paragraph = new RichParagraph();
                    }
                    else if (!JoinsTight(previous.Plain, line.Plain))
                    {
                        paragraph.Runs.Add(new RichRun(" ", line.Runs[0].Size, line.Runs[0].Bold, line.Runs[0].Italic));
                    }
                }
                paragraph.Runs.AddRange(line.Runs);
            }
            output.Paragraphs.Add(paragraph);
        }
        TextFix.Radicals(output);
        if (string.IsNullOrWhiteSpace(output.Plain)) throw new FWError("這個 PDF 沒有文字層，試試「工具 → 識字」");
        return output;
    }

    static List<Line> ReadLines(UglyToad.PdfPig.Content.Page page)
    {
        var letters = page.Letters.Where(l => !string.IsNullOrEmpty(l.Value)).ToList();
        var rows = new List<List<UglyToad.PdfPig.Content.Letter>>();
        // Group letters into rows by baseline, in content order (top to bottom).
        foreach (var letter in letters.OrderByDescending(l => Math.Round(l.StartBaseLine.Y, 1)).ThenBy(l => l.StartBaseLine.X))
        {
            var size = Math.Max(letter.PointSize, 1);
            var row = rows.LastOrDefault(r => Math.Abs(r[0].StartBaseLine.Y - letter.StartBaseLine.Y) < size * 0.4);
            if (row == null) rows.Add(row = new());
            row.Add(letter);
        }
        var lines = new List<Line>();
        foreach (var row in rows.OrderByDescending(r => r[0].StartBaseLine.Y))
        {
            row.Sort((a, b) => a.StartBaseLine.X.CompareTo(b.StartBaseLine.X));
            var runs = new List<RichRun>();
            var sb = new StringBuilder();
            UglyToad.PdfPig.Content.Letter? last = null;
            foreach (var l in row)
            {
                var bold = IsBold(l.FontName);
                var italic = IsItalic(l.FontName);
                var text = l.Value;
                if (last != null && !string.IsNullOrWhiteSpace(text) && !last.Value.EndsWith(' '))
                {
                    var spacing = l.StartBaseLine.X - last.EndBaseLine.X;
                    if (spacing > Math.Max(last.PointSize, 1) * 0.25) text = " " + text;
                }
                var size = l.PointSize;
                if (runs.Count > 0 && runs[^1].Bold == bold && runs[^1].Italic == italic && Math.Abs(runs[^1].Size - size) < 0.6)
                    runs[^1] = runs[^1] with { Text = runs[^1].Text + text };
                else
                    runs.Add(new RichRun(text, size, bold, italic));
                sb.Append(text);
                last = l;
            }
            var plain = sb.ToString().Trim();
            if (plain.Length == 0) continue;
            // Trim the line's own leading/trailing whitespace inside the runs.
            runs[0] = runs[0] with { Text = runs[0].Text.TrimStart() };
            runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd() };
            runs.RemoveAll(r => r.Text.Length == 0);
            double minX = row.Min(l => l.GlyphRectangle.Left), maxX = row.Max(l => l.GlyphRectangle.Right);
            double minY = row.Min(l => Math.Min(l.GlyphRectangle.Bottom, l.StartBaseLine.Y - l.PointSize * 0.2));
            double maxY = row.Max(l => Math.Max(l.GlyphRectangle.Top, l.StartBaseLine.Y + l.PointSize * 0.75));
            var maxSize = row.Max(l => l.PointSize);
            lines.Add(new Line(runs, plain, minX, minY, maxY, maxX - minX, maxSize > 0 ? maxSize : maxY - minY));
        }
        return lines;
    }

    static bool IsBold(string? font) => font != null && Regex.IsMatch(font, "Bold|Black|Heavy|Semibold|SemiBold|Demi|W[6-9]", RegexOptions.IgnoreCase);
    static bool IsItalic(string? font) => font != null && Regex.IsMatch(font, "Italic|Oblique", RegexOptions.IgnoreCase);

    static bool IsListItem(string text)
    {
        if (text.Length > 0 && "•◦▪●·‣-–—*".Contains(text[0])) return true;
        return Regex.IsMatch(text, @"^(\d{1,3}|[a-zA-Z])[.)、]\s*\S")
            || Regex.IsMatch(text, @"^[（(]\d{1,3}[)）]")
            || Regex.IsMatch(text, @"^[一二三四五六七八九十]+、");
    }

    static bool EndsSentence(string text) => text.Length > 0 && "。！？!?.:：;；」”)）".Contains(text[^1]);

    /// Chinese text joins across a line break without a space; Latin text needs one.
    static bool JoinsTight(string before, string after)
    {
        if (before.Length == 0 || after.Length == 0) return true;
        var a = char.ConvertToUtf32(before, before.Length - 1 - (char.IsLowSurrogate(before[^1]) && before.Length > 1 ? 1 : 0));
        var b = char.ConvertToUtf32(after, 0);
        return TextFix.IsCJK(a) || TextFix.IsCJK(b);
    }

    public static async Task<OpResult> ToText(string path, string fmt)
    {
        var text = await Task.Run(() => Attributed(path));
        var output = Out.Url(path, fmt);
        if (fmt == "txt") await File.WriteAllTextAsync(output, text.Plain);
        else await DocOps.Write(text, output, fmt);
        return new OpResult(output);
    }

    public static OpResult Compress(string path)
    {
        using var doc = Open(path, PdfDocumentOpenMode.Modify);
        int changed = 0;
        foreach (var obj in doc.Internals.GetAllObjects())
        {
            if (obj is not PdfDictionary dict || dict.Stream == null) continue;
            if (dict.Elements.GetName("/Subtype") != "/Image") continue;
            try { if (Recompress(dict)) changed++; } catch { }
        }
        doc.Options.CompressContentStreams = true;
        doc.Options.NoCompression = false;
        var output = Out.Url(path, "pdf", "壓縮");
        doc.Save(output);
        try
        {
            return ImageOps.ShrinkResult(path, output);
        }
        catch (FWError)
        {
            throw new FWError("這個 PDF 已經很精簡了");
        }
    }

    /// Re-encodes one image XObject as a screen-sized JPEG (like PDFKit's "optimize images for screen").
    static bool Recompress(PdfDictionary image)
    {
        if (image.Elements.ContainsKey("/ImageMask") && image.Elements.GetBoolean("/ImageMask")) return false;
        var filter = image.Elements["/Filter"];
        var filterName = filter is PdfArray arr ? (arr.Elements.Count == 1 ? arr.Elements.GetName(0) : "") : image.Elements.GetName("/Filter");
        int width = image.Elements.GetInteger("/Width"), height = image.Elements.GetInteger("/Height");
        if (width < 64 || height < 64) return false;
        var raw = image.Stream.Value;
        MagickImage? picture = null;
        try
        {
            if (filterName == "/DCTDecode")
            {
                if (image.Elements.ContainsKey("/Decode")) return false;
                picture = new MagickImage(raw);
            }
            else if (filterName == "/FlateDecode")
            {
                if (image.Elements.GetInteger("/BitsPerComponent") != 8 || image.Elements.ContainsKey("/Decode")) return false;
                int channels = Channels(image.Elements["/ColorSpace"]);
                if (channels == 0) return false;
                if (!image.Stream.TryUnfilter()) return false;
                var pixels = image.Stream.Value;
                if (pixels.Length < width * height * channels) return false;
                picture = new MagickImage(pixels, new MagickReadSettings
                {
                    Width = (uint)width, Height = (uint)height, Depth = 8,
                    Format = channels == 1 ? MagickFormat.Gray : MagickFormat.Rgb,
                });
            }
            else return false;

            var longSide = Math.Max(picture.Width, picture.Height);
            if (longSide > 1600) ImageOps.Resize(picture, 1600.0 / longSide);
            var gray = picture.ColorSpace == ColorSpace.Gray || picture.ColorType is ColorType.Grayscale or ColorType.GrayscaleAlpha;
            picture.ColorSpace = gray ? ColorSpace.Gray : ColorSpace.sRGB;
            picture.Strip();
            picture.Quality = 60;
            var jpeg = picture.ToByteArray(MagickFormat.Jpeg);
            if (jpeg.Length >= raw.Length * 0.9) { if (filterName == "/FlateDecode") image.Stream.Value = raw; return false; }
            image.Stream.Value = jpeg;
            image.Elements.SetName("/Filter", "/DCTDecode");
            image.Elements.Remove("/DecodeParms");
            image.Elements.SetInteger("/Width", (int)picture.Width);
            image.Elements.SetInteger("/Height", (int)picture.Height);
            image.Elements.SetInteger("/BitsPerComponent", 8);
            image.Elements.SetName("/ColorSpace", gray ? "/DeviceGray" : "/DeviceRGB");
            image.Elements.SetInteger("/Length", jpeg.Length);
            return true;
        }
        finally { picture?.Dispose(); }
    }

    static int Channels(PdfItem? space)
    {
        switch (space)
        {
            case PdfName name:
                return name.Value switch { "/DeviceRGB" => 3, "/DeviceGray" => 1, _ => 0 };
            case PdfReference reference:
                return Channels(reference.Value);
            case PdfArray array when array.Elements.Count >= 2 && array.Elements.GetName(0) == "/ICCBased":
                var profile = array.Elements[1] is PdfReference r ? r.Value as PdfDictionary : array.Elements[1] as PdfDictionary;
                var n = profile?.Elements.GetInteger("/N") ?? 0;
                return n is 1 or 3 ? n : 0;
            default:
                return 0;
        }
    }

    public static OpResult Split(string path)
    {
        using var doc = Open(path, PdfDocumentOpenMode.Import);
        if (doc.PageCount <= 1) throw new FWError("只有 1 頁，不用拆");
        var folder = Out.Folder(path, "拆分");
        var baseName = Out.BaseName(path);
        for (int i = 0; i < doc.PageCount; i++)
        {
            using var single = new PdfDocument();
            single.AddPage(doc.Pages[i]);
            single.Save(Path.Combine(folder, $"{baseName}-{i + 1}.pdf"));
        }
        return new OpResult(folder, $"拆成 {doc.PageCount} 個檔案");
    }

    /// PDFs and images, in drag order, into one document.
    public static string Merge(IReadOnlyList<string> paths)
    {
        using var merged = new PdfDocument();
        var tmp = Out.TempDir();
        try
        {
            for (int n = 0; n < paths.Count; n++)
            {
                var path = paths[n];
                string source;
                switch (FileKinds.Of(path))
                {
                    case FileKind.Pdf:
                        source = path;
                        break;
                    case FileKind.Image:
                        source = Path.Combine(tmp, $"{n}.pdf");
                        using (var image = ImageOps.Load(path)) PdfMaker.Write(new[] { image }, source);
                        break;
                    default:
                        continue;
                }
                using var doc = Open(source, PdfDocumentOpenMode.Import);
                for (int i = 0; i < doc.PageCount; i++) merged.AddPage(doc.Pages[i]);
            }
            if (merged.PageCount == 0 || paths.Count == 0) throw new FWError("沒有可以合併的頁面");
            var output = Out.Url(paths[0], "pdf", "合併");
            merged.Save(output);
            return output;
        }
        finally { Out.TryDelete(tmp); }
    }

    public static OpResult Rotate(string path)
    {
        using var doc = Open(path, PdfDocumentOpenMode.Modify);
        foreach (var page in doc.Pages) page.Rotate = (page.Rotate + 90) % 360;
        var output = Out.Url(path, "pdf", "旋轉");
        doc.Save(output);
        return new OpResult(output);
    }

    /// Every page redrawn in grey at print resolution (the Mac runs Quartz's "Gray Tone" filter).
    public static async Task<OpResult> Mono(string path, ProgressFn progress)
    {
        var pdf = await File.ReadAllBytesAsync(path);
        var sizes = Pages(pdf);
        var output = Out.Url(path, "pdf", "黑白");
        await Task.Run(() =>
        {
            using var doc = new PdfDocument();
            doc.Info.Creator = "格式輪盤";
            for (int i = 0; i < sizes.Count; i++)
            {
                var size = sizes[i];
                using var bitmap = Render(pdf, i, size, 200.0 / 72, gray: true);
                using var image = ImageOps.FromSkia(bitmap);
                image.Grayscale();
                image.ColorSpace = ColorSpace.Gray;
                image.Quality = 85;
                var page = doc.AddPage();
                page.Width = PdfSharp.Drawing.XUnit.FromPoint(size.Width);
                page.Height = PdfSharp.Drawing.XUnit.FromPoint(size.Height);
                using var ms = new MemoryStream(image.ToByteArray(MagickFormat.Jpeg));
                using var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page);
                using var ximg = PdfSharp.Drawing.XImage.FromStream(ms);
                gfx.DrawImage(ximg, 0, 0, size.Width, size.Height);
                progress((double)(i + 1) / sizes.Count);
            }
            doc.Save(output);
        });
        return new OpResult(output);
    }

    public static async Task<OpResult> Ocr(string path, ProgressFn progress)
    {
        var pdf = await File.ReadAllBytesAsync(path);
        var sizes = Pages(pdf);
        var parts = new List<string>();
        for (int i = 0; i < sizes.Count; i++)
        {
            using var bitmap = await Task.Run(() => Render(pdf, i, sizes[i], 2));
            using var image = ImageOps.FromSkia(bitmap);
            parts.Add(await ImageOps.RecognizeText(image));
            progress((double)(i + 1) / sizes.Count);
        }
        var text = string.Join("\n\n", parts).Trim();
        if (text.Length == 0) throw new FWError("沒認出文字");
        var output = Out.Url(path, "txt", "文字");
        await File.WriteAllTextAsync(output, text);
        return new OpResult(output, $"認出 {Fmt.Count(text.Length)} 字，已複製", text);
    }
}

public static class TextFix
{
    /// Chinese PDFs often extract as radical code points (⽂ ⻓ ⻔ …) because the font shares one glyph
    /// between a radical and the ordinary character. Kangxi radicals fold via NFKC; the supplement
    /// radicals have no decomposition, so they are mapped by hand.
    static readonly Dictionary<int, string> Supplement = new()
    {
        [0x2E9F] = "母", [0x2EA0] = "民", [0x2EC4] = "西", [0x2EC5] = "見", [0x2EC6] = "角", [0x2EC8] = "訁", [0x2EC9] = "貝",
        [0x2ECB] = "車", [0x2ECE] = "辶", [0x2ED0] = "釒", [0x2ED3] = "長", [0x2ED4] = "門", [0x2ED7] = "雨", [0x2ED8] = "青",
        [0x2EDA] = "頁", [0x2EDB] = "風", [0x2EDC] = "飛", [0x2EDD] = "食", [0x2EE0] = "飠", [0x2EE2] = "馬", [0x2EE4] = "鬼",
        [0x2EE5] = "魚", [0x2EE6] = "鳥", [0x2EE7] = "滷", [0x2EE8] = "麥", [0x2EE9] = "黃", [0x2EEA] = "黽", [0x2EEC] = "齊",
        [0x2EEE] = "齒", [0x2EF0] = "龍", [0x2EF3] = "龜",
    };

    public static string Fix(string s)
    {
        if (!s.Any(c => c >= 0x2E80 && c <= 0x2FD5)) return s;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c >= 0x2F00 && c <= 0x2FD5)
            {
                var folded = c.ToString().Normalize(NormalizationForm.FormKC);
                sb.Append(folded.Length == 1 ? folded : c.ToString());
            }
            else if (c >= 0x2E80 && c <= 0x2EF3 && Supplement.TryGetValue(c, out var mapped)) sb.Append(mapped);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static void Radicals(RichText text)
    {
        foreach (var p in text.Paragraphs)
            for (int i = 0; i < p.Runs.Count; i++)
                p.Runs[i] = p.Runs[i] with { Text = Fix(p.Runs[i].Text) };
    }

    public static bool IsCJK(int v) =>
        (v >= 0x2E80 && v <= 0x2FDF) || (v >= 0x3000 && v <= 0x303F) || (v >= 0x3400 && v <= 0x4DBF) || (v >= 0x4E00 && v <= 0x9FFF)
        || (v >= 0xF900 && v <= 0xFAFF) || (v >= 0xFF00 && v <= 0xFFEF) || (v >= 0x20000 && v <= 0x2FA1F);
}
