using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace FormatWheel.Win;

/// Fills Core's Platform hooks with Windows implementations.
static class PlatformWin
{
    public static void Install()
    {
        Platform.SetClipboard = SetClipboard;
        Platform.DisplayName = DisplayName;
        Platform.RecognizeText = Recognize;
        Platform.EncodeHeic = EncodeHeic;
    }

    static void SetClipboard(string text)
    {
        void Set()
        {
            for (int i = 0; i < 10; i++)
            {
                try { System.Windows.Clipboard.SetDataObject(text, true); return; }
                catch (System.Runtime.InteropServices.COMException) { Thread.Sleep(40); }
            }
        }
        var d = System.Windows.Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) Set(); else d.Invoke(Set);
    }

    static string DisplayName(string path)
    {
        var info = new Native.SHFILEINFO();
        if (Native.SHGetFileInfo(path, 0, ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.SHFILEINFO>(), Native.SHGFI_DISPLAYNAME) != IntPtr.Zero
            && !string.IsNullOrEmpty(info.szDisplayName))
            return info.szDisplayName;
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    // MARK: - OCR

    static bool enginesReady;
    static OcrEngine? cjkEngine, latinEngine;

    static OcrEngine? Create(params string[] tags)
    {
        foreach (var tag in tags)
        {
            try
            {
                var lang = new Language(tag);
                if (OcrEngine.IsLanguageSupported(lang) && OcrEngine.TryCreateFromLanguage(lang) is { } e) return e;
            }
            catch { }
        }
        return null;
    }

    /// The Chinese engine reads the page; an English one, when installed, re-reads the Latin runs (the Chinese engine turns "Hello" into "He110").
    static (OcrEngine? main, OcrEngine? latin) Engines()
    {
        if (!enginesReady)
        {
            cjkEngine = Create("zh-Hant-TW", "zh-Hant", "zh-TW", "zh-Hans-CN", "zh-Hans", "zh-CN");
            latinEngine = Create("en-US", "en-GB", "en");
            enginesReady = true;
        }
        var main = cjkEngine ?? latinEngine ?? OcrEngine.TryCreateFromUserProfileLanguages();
        return (main, cjkEngine != null ? latinEngine : null);
    }

    static async Task<string> Recognize(byte[] png)
    {
        var (ocr, latin) = Engines();
        if (ocr == null) throw new FWError("這台電腦沒有可用的識字語言：請在「設定 → 時間與語言 → 語言」加入中文或英文");
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.AsBuffer());
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        var max = OcrEngine.MaxImageDimension;
        // Only shrink to the engine's limit: enlarging made Windows OCR read worse in testing ("Hello" → "Hel 工 0").
        var transform = new BitmapTransform();
        if (w > max || h > max)
        {
            var k = (double)max / Math.Max(w, h);
            transform.ScaledWidth = (uint)Math.Round(w * k);
            transform.ScaledHeight = (uint)Math.Round(h * k);
            transform.InterpolationMode = BitmapInterpolationMode.Fant;
        }
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var result = await ocr.RecognizeAsync(bitmap);
        var latinWords = latin == null ? null
            : (await latin.RecognizeAsync(bitmap)).Lines.SelectMany(l => l.Words).ToList();
        var sb = new StringBuilder();
        foreach (var line in result.Lines) sb.AppendLine(JoinCjk(MergeLine(line, latinWords)));
        return sb.ToString();
    }

    static bool IsLatinWord(string s) => s.Length > 0 && s.All(c => c < 0x2E80);

    /// Replaces each run of Latin words in a Chinese-engine line with what the English engine read in the same place;
    /// without an English engine, fixes the 1→l / 0→o confusions inside Latin words.
    static string MergeLine(OcrLine line, List<OcrWord>? latinWords)
    {
        var words = line.Words;
        var parts = new List<string>();
        for (int i = 0; i < words.Count;)
        {
            if (!IsLatinWord(words[i].Text)) { parts.Add(words[i].Text); i++; continue; }
            int j = i;
            double left = double.MaxValue, right = double.MinValue, top = double.MaxValue, bottom = double.MinValue;
            while (j < words.Count && IsLatinWord(words[j].Text))
            {
                var r = words[j].BoundingRect;
                left = Math.Min(left, r.X); right = Math.Max(right, r.X + r.Width);
                top = Math.Min(top, r.Y); bottom = Math.Max(bottom, r.Y + r.Height);
                j++;
            }
            var run = words.Skip(i).Take(j - i).Select(x => x.Text).ToList();
            var replaced = latinWords?
                .Where(x =>
                {
                    var r = x.BoundingRect;
                    double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
                    return cx >= left - 2 && cx <= right + 2 && cy >= top - 2 && cy <= bottom + 2;
                })
                .OrderBy(x => x.BoundingRect.X)
                .Select(x => x.Text)
                .Where(IsLatinWord)
                .ToList();
            if (replaced is { Count: > 0 }) parts.AddRange(replaced);
            else parts.AddRange(run.Select(FixDigitsInWord));
            i = j;
        }
        return string.Join(" ", parts);
    }

    /// "He110" → "Hello": only in words with at least two letters whose other characters are all 0 or 1.
    static string FixDigitsInWord(string word)
    {
        int letters = word.Count(char.IsAsciiLetter);
        if (letters < 2 || word.Any(c => char.IsAsciiDigit(c) && c != '0' && c != '1') || !word.Any(c => c is '0' or '1')) return word;
        if (!word.All(c => char.IsAsciiLetter(c) || c is '0' or '1' or '\'' or '-')) return word;
        var upper = word.Where(char.IsAsciiLetter).All(char.IsUpper);
        return string.Concat(word.Select(c => c switch
        {
            '0' => upper ? 'O' : 'o',
            '1' => upper ? 'I' : 'l',
            _ => c,
        }));
    }

    /// Windows OCR puts a space between every CJK character; drop the ones that sit between two of them.
    static readonly Regex CjkGap = new(@"(?<=[\p{IsCJKUnifiedIdeographs}　-〿＀-￯])\s+(?=[\p{IsCJKUnifiedIdeographs}　-〿＀-￯])");
    static string JoinCjk(string s) => CjkGap.Replace(s, "");

    // MARK: - HEIC

    static async Task EncodeHeic(byte[] png, string path, int quality)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(png.AsBuffer());
        input.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(input);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        using var output = new InMemoryRandomAccessStream();
        BitmapEncoder encoder;
        try
        {
            var options = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(Math.Clamp(quality / 100.0, 0, 1), Windows.Foundation.PropertyType.Single) };
            encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.HeifEncoderId, output, options);
        }
        catch (Exception)
        {
            throw new FWError("這台電腦沒有 HEIC 編碼器：請從 Microsoft Store 安裝「HEIF 影像延伸模組」和「HEVC 影片延伸模組」");
        }
        encoder.SetSoftwareBitmap(bitmap);
        try { await encoder.FlushAsync(); }
        catch (Exception e)
        {
            throw new FWError("HEIC 編碼失敗（需要「HEVC 影片延伸模組」）：" + e.Message);
        }
        output.Seek(0);
        var bytes = new byte[output.Size];
        await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        await File.WriteAllBytesAsync(path, bytes);
    }
}
