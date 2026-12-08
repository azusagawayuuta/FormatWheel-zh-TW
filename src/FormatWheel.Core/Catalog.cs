using ImageMagick;

namespace FormatWheel;

public enum FileKind { Image, Pdf, Video, Audio, Document, Other }

public static class FileKinds
{
    public static string Title(this FileKind k) => k switch
    {
        FileKind.Image => "圖片",
        FileKind.Pdf => "PDF",
        FileKind.Video => "影片",
        FileKind.Audio => "音訊",
        FileKind.Document => "文件",
        _ => "檔案",
    };

    public static readonly HashSet<string> DocumentExts = new() { "txt", "text", "md", "markdown", "rtf", "rtfd", "html", "htm", "doc", "docx", "odt", "wordml", "webarchive" };
    public static readonly HashSet<string> ImageExts = new()
    {
        "png", "jpg", "jpeg", "jpe", "jfif", "heic", "heif", "hif", "webp", "avif", "gif", "tif", "tiff", "bmp", "ico", "psd", "tga",
        "dng", "cr2", "cr3", "nef", "arw", "orf", "rw2", "raf", "srw", "pef", "jxl", "exr", "hdr", "jp2", "j2k", "icns",
    };
    public static readonly HashSet<string> VideoExts = new() { "mp4", "mov", "m4v", "avi", "mkv", "webm", "flv", "wmv", "ts", "m2ts", "mts", "3gp", "ogv", "mpg", "mpeg", "vob", "qt" };
    public static readonly HashSet<string> AudioExts = new() { "mp3", "m4a", "aac", "wav", "aif", "aiff", "aifc", "flac", "opus", "ogg", "oga", "wma", "ape", "amr", "caf", "m4r", "m4b" };

    public static FileKind Of(string path)
    {
        var ext = Out.Ext(path).ToLowerInvariant();
        if (Directory.Exists(path)) return ext == "rtfd" ? FileKind.Document : FileKind.Other;
        if (ext == "pdf") return FileKind.Pdf;
        if (DocumentExts.Contains(ext)) return FileKind.Document;
        if (VideoExts.Contains(ext)) return FileKind.Video;
        if (AudioExts.Contains(ext)) return FileKind.Audio;
        if (ImageExts.Contains(ext)) return FileKind.Image;
        return FileKind.Other;
    }
}

/// One slot on the wheel.
public sealed record WheelOption
{
    public required string Id { get; init; }
    /// Big label drawn in the slot (format name); `Symbol` is used when this is null.
    public string? Big { get; init; }
    public string? Symbol { get; init; }
    /// Small caption under the icon — the slot's "ammo count".
    public string Ammo { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// Why the slot is unavailable.
    public string? Note { get; set; }
    /// Stat bar values (0...1) after the action, compared with the source's.
    public double[]? Stats { get; init; }
}

public sealed record WheelPage(string Name, WheelOption?[] Slots);

public sealed class WheelContext
{
    public required List<string> Files { get; init; }
    public required FileKind Kind { get; init; }
    public required List<WheelPage> Pages { get; init; }
    public required string Headline { get; set; }
    public required string Summary { get; set; }
    public required string[] StatLabels { get; init; }
    public required double[] Base { get; init; }
}

public static class Catalog
{
    public static WheelContext Context(IReadOnlyList<string> files)
    {
        var kinds = files.Select(FileKinds.Of).ToList();
        // The wheel follows the most common kind among the dragged files.
        var kind = files.Count == 0 ? FileKind.Other
            : kinds.GroupBy(k => k).OrderByDescending(g => g.Count()).ThenBy(g => kinds.IndexOf(g.Key)).First().Key;
        var sameKind = files.Where(f => FileKinds.Of(f) == kind).ToList();
        var exts = sameKind.Select(f => CanonicalExt(Out.Ext(f))).ToHashSet();
        string? currentExt = exts.Count == 1 ? exts.First() : null;

        List<WheelPage> pages;
        string[] labels = Array.Empty<string>();
        double[] @base = Array.Empty<double>();
        switch (kind)
        {
            case FileKind.Image:
                labels = new[] { "畫質", "壓縮率", "相容性", "透明" };
                @base = ImageTraits.GetValueOrDefault(currentExt ?? "") ?? ImageTraits["other"];
                pages = new() { ImageConvert(currentExt, sameKind.Count), ImageTools(@base, sameKind.Count) };
                break;
            case FileKind.Pdf:
                labels = new[] { "版式還原", "可編輯", "體積小", "相容性" };
                @base = PdfTraits["pdf"];
                pages = new() { PdfConvert(), PdfTools(@base, sameKind.Count) };
                break;
            case FileKind.Video:
                labels = new[] { "畫質", "壓縮率", "相容性" };
                @base = VideoTraits.GetValueOrDefault(currentExt ?? "") ?? VideoTraits["other"];
                pages = new() { VideoConvert(currentExt), VideoTools(@base) };
                break;
            case FileKind.Audio:
                labels = new[] { "音質", "壓縮率", "相容性" };
                @base = AudioTraits.GetValueOrDefault(currentExt ?? "") ?? AudioTraits["other"];
                pages = new() { AudioConvert(currentExt), AudioTools(@base) };
                break;
            case FileKind.Document:
                labels = new[] { "排版還原", "可編輯", "相容性" };
                @base = DocTraits.GetValueOrDefault(currentExt ?? "") ?? DocTraits["other"];
                pages = new() { DocConvert(currentExt), DocTools(exts.Count == 1 && exts.Contains("docx")) };
                break;
            default:
                pages = new() { GenericPage(files) };
                break;
        }

        string headline, summary;
        if (files.Count == 1)
        {
            headline = Path.GetFileName(files[0].TrimEnd('\\', '/'));
            summary = Describe(files[0], kind);
        }
        else
        {
            headline = $"{files.Count} 個檔案";
            var total = files.Sum(Fmt.Size);
            var skipped = files.Count - sameKind.Count;
            summary = Fmt.Bytes(total) + " · " + kind.Title() + (skipped > 0 ? $" · 另有 {skipped} 個會跳過" : "");
        }
        return new WheelContext { Files = files.ToList(), Kind = kind, Pages = pages, Headline = headline, Summary = summary, StatLabels = labels, Base = @base };
    }

    /// Every option id the engine understands, for `--run` and tests.
    public static List<string> AllIds()
    {
        var sample = new List<WheelPage>
        {
            ImageConvert(null, 1), ImageTools(ImageTraits["png"], 1),
            PdfConvert(), PdfTools(PdfTraits["pdf"], 2),
            VideoConvert(null), VideoTools(VideoTraits["mp4"]),
            AudioConvert(null), AudioTools(AudioTraits["mp3"]),
            DocConvert(null), DocTools(true),
            GenericPage(Array.Empty<string>()),
        };
        var seen = new HashSet<string>();
        return sample.SelectMany(p => p.Slots).Where(s => s != null).Select(s => s!.Id).Where(seen.Add).ToList();
    }

    public static string CanonicalExt(string ext) => ext.ToLowerInvariant() switch
    {
        "jpeg" or "jpe" => "jpg",
        "tif" => "tiff",
        "heif" => "heic",
        "htm" => "html",
        "markdown" => "md",
        "aif" or "aifc" => "aiff",
        "oga" or "ogg" => "opus",
        var e => e,
    };

    static string Describe(string path, FileKind kind)
    {
        var parts = new List<string> { Fmt.Bytes(Fmt.Size(path)) };
        if (kind == FileKind.Image)
        {
            try
            {
                var info = new MagickImageInfo(path);
                if (info.Width > 0) parts.Add($"{info.Width}×{info.Height}");
            }
            catch { }
        }
        var ext = Out.Ext(path).ToUpperInvariant();
        parts.Add(ext.Length == 0 ? kind.Title() : ext);
        return string.Join(" · ", parts);
    }

    // MARK: - Stats tables

    public static readonly Dictionary<string, double[]> ImageTraits = new()
    {
        ["png"] = new[] { 1.00, 0.35, 1.00, 1.00 },
        ["jpg"] = new[] { 0.74, 0.78, 1.00, 0.00 },
        ["heic"] = new[] { 0.84, 0.90, 0.55, 1.00 },
        ["webp"] = new[] { 0.80, 0.86, 0.82, 1.00 },
        ["avif"] = new[] { 0.86, 0.95, 0.60, 0.00 },
        ["pdf"] = new[] { 1.00, 0.40, 0.95, 1.00 },
        ["gif"] = new[] { 0.30, 0.55, 1.00, 0.50 },
        ["tiff"] = new[] { 1.00, 0.20, 0.70, 1.00 },
        ["bmp"] = new[] { 1.00, 0.05, 0.85, 0.00 },
        ["other"] = new[] { 0.92, 0.30, 0.45, 0.50 },
    };

    public static readonly Dictionary<string, double[]> PdfTraits = new()
    {
        ["pdf"] = new[] { 1.00, 0.15, 0.60, 0.95 },
        ["png"] = new[] { 0.95, 0.00, 0.40, 1.00 },
        ["jpg"] = new[] { 0.88, 0.00, 0.72, 1.00 },
        ["long"] = new[] { 0.90, 0.00, 0.62, 1.00 },
        ["docx"] = new[] { 0.55, 0.95, 0.70, 0.90 },
        ["txt"] = new[] { 0.08, 1.00, 1.00, 1.00 },
        ["md"] = new[] { 0.35, 1.00, 0.95, 0.80 },
        ["rtf"] = new[] { 0.50, 0.90, 0.60, 0.75 },
        ["html"] = new[] { 0.45, 0.80, 0.75, 0.95 },
    };

    public static readonly Dictionary<string, double[]> VideoTraits = new()
    {
        ["mp4"] = new[] { 0.85, 0.70, 1.00 },
        ["m4v"] = new[] { 0.85, 0.70, 0.90 },
        ["mov"] = new[] { 0.95, 0.45, 0.75 },
        ["hevc"] = new[] { 0.90, 0.88, 0.70 },
        ["webm"] = new[] { 0.82, 0.85, 0.70 },
        ["mkv"] = new[] { 0.90, 0.72, 0.50 },
        ["avi"] = new[] { 0.70, 0.40, 0.55 },
        ["gif"] = new[] { 0.20, 0.10, 1.00 },
        ["mp3"] = new[] { 0.00, 0.97, 1.00 },
        ["m4a"] = new[] { 0.00, 0.96, 0.92 },
        ["wav"] = new[] { 0.00, 0.80, 0.95 },
        ["other"] = new[] { 0.80, 0.60, 0.50 },
    };

    public static readonly Dictionary<string, double[]> AudioTraits = new()
    {
        ["mp3"] = new[] { 0.70, 0.80, 1.00 },
        ["m4a"] = new[] { 0.80, 0.82, 0.92 },
        ["aac"] = new[] { 0.78, 0.82, 0.85 },
        ["wav"] = new[] { 1.00, 0.00, 0.95 },
        ["aiff"] = new[] { 1.00, 0.00, 0.70 },
        ["flac"] = new[] { 1.00, 0.50, 0.65 },
        ["opus"] = new[] { 0.82, 0.92, 0.55 },
        ["alac"] = new[] { 1.00, 0.45, 0.70 },
        ["m4r"] = new[] { 0.80, 0.82, 0.40 },
        ["caf"] = new[] { 0.95, 0.30, 0.40 },
        ["other"] = new[] { 0.75, 0.60, 0.50 },
    };

    public static readonly Dictionary<string, double[]> DocTraits = new()
    {
        ["pdf"] = new[] { 1.00, 0.15, 1.00 },
        ["docx"] = new[] { 0.85, 1.00, 0.95 },
        ["doc"] = new[] { 0.75, 0.90, 0.85 },
        ["txt"] = new[] { 0.10, 1.00, 1.00 },
        ["md"] = new[] { 0.40, 1.00, 0.75 },
        ["html"] = new[] { 0.70, 0.80, 0.95 },
        ["rtf"] = new[] { 0.75, 0.90, 0.80 },
        ["rtfd"] = new[] { 0.80, 0.90, 0.60 },
        ["odt"] = new[] { 0.80, 0.95, 0.60 },
        ["other"] = new[] { 0.60, 0.80, 0.60 },
    };

    static double[] Adjusted(double[] @base, Dictionary<int, Func<double, double>> changes) =>
        @base.Select((v, i) => Math.Min(1, Math.Max(0, changes.TryGetValue(i, out var f) ? f(v) : v))).ToArray();

    // MARK: - Pages

    static WheelOption Format(string id, string key, string big, string ammo, string title, string detail,
                              string? current, Dictionary<string, double[]> traits, string[]? aliases = null, string? requires = null)
    {
        var o = new WheelOption { Id = id, Big = big, Ammo = ammo, Title = title, Detail = detail, Stats = traits.GetValueOrDefault(key) };
        if (current != null && (current == key || (aliases?.Contains(current) ?? false)))
        {
            o.Enabled = false;
            o.Ammo = "當前";
            o.Note = $"已經是 {big} 了";
        }
        else if (requires != null && !Shell.Has(requires))
        {
            o.Enabled = false;
            o.Ammo = "未裝備";
            o.Note = Shell.InstallHint(requires);
        }
        return o;
    }

    static WheelOption Opt(string id, string? symbol, string ammo, string title, string detail, double[]? stats = null, string? big = null) =>
        new() { Id = id, Symbol = symbol, Big = big, Ammo = ammo, Title = title, Detail = detail, Stats = stats };

    static WheelPage ImageConvert(string? current, int count)
    {
        var t = ImageTraits;
        var pdf = Format("img.to.pdf", "pdf", "PDF", "文件", "PDF", "一張圖一頁，方便傳送和列印", null, t);
        if (count > 1)
        {
            pdf.Title = "合併成 PDF";
            pdf.Detail = $"{count} 張圖按順序合成一個 PDF";
            pdf.Ammo = "合併";
        }
        return new WheelPage("格式轉換", new WheelOption?[]
        {
            Format("img.to.png", "png", "PNG", "無損", "PNG", "無損畫質，支持透明背景", current, t),
            Format("img.to.jpg", "jpg", "JPG", "通用", "JPG", "到哪都能開啟，體積適中", current, t),
            Format("img.to.heic", "heic", "HEIC", "蘋果", "HEIC", "蘋果相簿格式，小而清晰", current, t),
            Format("img.to.webp", "webp", "WEBP", "網頁", "WebP", "網頁常用，小體積高畫質", current, t, requires: "cwebp"),
            pdf,
            Format("img.to.avif", "avif", "AVIF", "極小", "AVIF", "新一代格式，體積最小（不保留透明）", current, t, requires: "ffmpeg"),
            Format("img.to.gif", "gif", "GIF", "256色", "GIF", "老牌格式，只有 256 種顏色", current, t),
            Format("img.to.tiff", "tiff", "TIFF", "印刷", "TIFF", "無損大檔案，適合印刷和存檔", current, t),
        });
    }

    static WheelPage ImageTools(double[] b, int count) => new("工具", new WheelOption?[]
    {
        Opt("img.compress", "arrow.down.right.and.arrow.up.left", "壓縮", "壓縮", "肉眼幾乎看不出差別，體積大幅縮小",
            Adjusted(b, new() { [0] = v => v * 0.9, [1] = v => v + 0.35 })),
        Opt("img.half", "minus.magnifyingglass", "縮小一半", "縮小一半", "長寬各減半，體積約剩四分之一",
            Adjusted(b, new() { [0] = v => v * 0.7, [1] = v => v + 0.3 })),
        Opt("img.cutout", "scissors", "摳圖", "摳圖", "自動識別主體，去掉背景，匯出透明 PNG", Adjusted(b, new() { [3] = _ => 1 })),
        Opt("img.ocr", "text.viewfinder", "識字", "識字", "認出圖裡的文字，直接複製到剪貼簿"),
        Opt("img.mono", "circle.lefthalf.filled", "黑白", "黑白", "一鍵變成黑白照片"),
        Opt("img.rotate", "rotate.right", "旋轉", "旋轉", "順時針轉 90°"),
        Opt("img.strip", "location.slash", "去隱私", "去隱私", "抹掉 GPS 位置和拍攝資訊，發圖更安心"),
        Opt("img.backdrop", "photo.artframe", "加背景", "加背景", "加漸變背景、圓角和陰影，截圖秒變精緻"),
    });

    static WheelPage PdfConvert()
    {
        var t = PdfTraits;
        WheelOption O(string id, string key, string big, string ammo, string title, string detail) =>
            new() { Id = id, Big = big, Ammo = ammo, Title = title, Detail = detail, Stats = t.GetValueOrDefault(key) };
        return new WheelPage("格式轉換", new WheelOption?[]
        {
            O("pdf.to.png", "png", "PNG", "每頁一張", "PNG 圖片", "每頁匯出一張清晰圖片"),
            O("pdf.to.jpg", "jpg", "JPG", "每頁一張", "JPG 圖片", "每頁一張，體積更小"),
            O("pdf.to.long", "long", "長圖", "拼接", "長圖", "所有頁面拼成一張長圖，方便發朋友圈"),
            O("pdf.to.docx", "docx", "DOCX", "Word", "Word 文件", "提取文字和格式，可以繼續編輯"),
            O("pdf.to.txt", "txt", "TXT", "純文字", "純文本", "只要文字，最乾淨"),
            O("pdf.to.md", "md", "MD", "Markdown", "Markdown", "帶標題層級的純文本，適合餵給 AI"),
            O("pdf.to.rtf", "rtf", "RTF", "富文本", "RTF", "保留基本格式的文本"),
            O("pdf.to.html", "html", "HTML", "網頁", "HTML 網頁", "轉成網頁，瀏覽器直接開啟"),
        });
    }

    static WheelPage PdfTools(double[] b, int count)
    {
        var merge = Opt("pdf.merge", "square.stack.3d.down.right", "合併", "合併", $"把拖進來的 {count} 個 PDF 按順序合成一個");
        if (count < 2)
        {
            merge.Enabled = false;
            merge.Note = "同時拖 2 個以上 PDF 才能合併";
        }
        return new WheelPage("工具", new WheelOption?[]
        {
            Opt("pdf.compress", "arrow.down.right.and.arrow.up.left", "壓縮", "壓縮", "壓縮裡面的圖片，體積變小",
                Adjusted(b, new() { [0] = v => v * 0.92, [2] = v => v + 0.3 })),
            Opt("pdf.split", "scissors", "拆頁", "拆頁", "每一頁拆成單獨的 PDF"),
            merge,
            Opt("pdf.rotate", "rotate.right", "旋轉", "旋轉", "所有頁面順時針轉 90°"),
            Opt("pdf.mono", "circle.lefthalf.filled", "黑白", "黑白", "轉成灰度，列印省彩墨"),
            Opt("pdf.ocr", "text.viewfinder", "識字", "識字", "掃描件也能認出文字，複製到剪貼簿"),
            Strip("pdf.strip", "抹掉作者、製作軟體和建立時間，甩掉警察"),
            ZipOption,
        });
    }

    /// 去隱私: clears the wanted level (location, device, author…).
    public static WheelOption Strip(string id, string detail) => Opt(id, "location.slash", "去隱私", "去隱私", detail);

    static WheelPage VideoConvert(string? current)
    {
        var t = VideoTraits;
        return new WheelPage("格式轉換", new WheelOption?[]
        {
            Format("vid.to.mp4", "mp4", "MP4", "通用", "MP4", "最通用的影片格式", current, t, aliases: new[] { "m4v" }, requires: "ffmpeg"),
            Format("vid.to.mov", "mov", "MOV", "蘋果", "MOV", "蘋果剪輯軟體最愛", current, t, requires: "ffmpeg"),
            Format("vid.to.hevc", "hevc", "HEVC", "H.265", "HEVC / H.265", "畫質不變，體積約減半", null, t, requires: "ffmpeg"),
            Format("vid.to.webm", "webm", "WEBM", "網頁", "WebM", "網頁播放用的開源格式", current, t, requires: "ffmpeg"),
            Format("vid.to.gif", "gif", "GIF", "動圖", "GIF 動圖", "轉成動圖（最多取前 30 秒）", current, t, requires: "ffmpeg"),
            Format("vid.to.mp3", "mp3", "MP3", "提取音訊", "MP3 音訊", "只要聲音，最通用", null, t, requires: "ffmpeg"),
            Format("vid.to.m4a", "m4a", "M4A", "提取音訊", "M4A 音訊", "只要聲音，蘋果裝置友好", null, t, requires: "ffmpeg"),
            Format("vid.to.wav", "wav", "WAV", "無損音訊", "WAV 音訊", "只要聲音，無損大檔案", null, t, requires: "ffmpeg"),
        });
    }

    static WheelPage VideoTools(double[] b)
    {
        var hasFFmpeg = Shell.Has("ffmpeg");
        var slots = new WheelOption?[]
        {
            Opt("vid.compress", "arrow.down.right.and.arrow.up.left", "壓縮", "壓縮", "1080P 以內，體積通常小一半以上",
                Adjusted(b, new() { [0] = v => v * 0.88, [1] = v => v + 0.3, [2] = _ => 1 })),
            Opt("vid.mute", "speaker.slash.fill", "靜音", "靜音", "去掉聲音，畫面不動"),
            Opt("vid.720p", null, "降解析度", "720P", "縮到 720P，發訊息更快", Adjusted(b, new() { [0] = v => Math.Min(v, 0.6), [1] = v => v + 0.25 }), big: "720P"),
            Opt("vid.cover", "photo", "封面", "截封面", "擷取一幀存成 JPG"),
            Opt("vid.fast", null, "加速", "2 倍速", "整體加速一倍，聲音同步變快", big: "2×"),
            Opt("vid.slow", "tortoise.fill", "慢放", "慢放", "0.5 倍速，就像開了子彈時間"),
            Strip("vid.strip", "抹掉拍攝地點、機型和時間，不重新壓縮"),
            ZipOption,
        };
        if (!hasFFmpeg)
            for (int i = 0; i < 7; i++) { slots[i]!.Enabled = false; slots[i]!.Ammo = "未裝備"; slots[i]!.Note = Shell.InstallHint("ffmpeg"); }
        return new WheelPage("工具", slots);
    }

    static WheelPage AudioConvert(string? current)
    {
        var t = AudioTraits;
        var tone = Opt("aud.to.m4r", "bell.fill", "鈴聲", "iPhone 鈴聲", "擷取前 40 秒，做成 iPhone 鈴聲", t["m4r"]);
        if (!Shell.Has("ffmpeg")) { tone.Enabled = false; tone.Ammo = "未裝備"; tone.Note = Shell.InstallHint("ffmpeg"); }
        return new WheelPage("格式轉換", new WheelOption?[]
        {
            Format("aud.to.mp3", "mp3", "MP3", "通用", "MP3", "最通用的音訊格式", current, t, requires: "ffmpeg"),
            Format("aud.to.m4a", "m4a", "M4A", "AAC", "M4A", "蘋果預設，同體積音質更好", current, t, aliases: new[] { "aac" }, requires: "ffmpeg"),
            Format("aud.to.wav", "wav", "WAV", "無損", "WAV", "無損大檔案，剪輯常用", current, t, requires: "ffmpeg"),
            Format("aud.to.flac", "flac", "FLAC", "無失真壓縮", "FLAC", "無損，體積約為 WAV 的一半", current, t, requires: "ffmpeg"),
            Format("aud.to.aiff", "aiff", "AIFF", "蘋果無損", "AIFF", "蘋果的無損格式", current, t, requires: "ffmpeg"),
            Format("aud.to.opus", "opus", "OPUS", "極小", "Opus", "體積極小，人聲特別清晰", current, t, requires: "ffmpeg"),
            Format("aud.to.alac", "alac", "ALAC", "蘋果無損", "ALAC", "蘋果無失真壓縮，音樂 App 直接播", null, t, requires: "ffmpeg"),
            tone,
        });
    }

    static WheelPage AudioTools(double[] b)
    {
        var slots = new WheelOption?[]
        {
            Opt("aud.compress", "arrow.down.right.and.arrow.up.left", "壓縮", "壓縮", "轉成 96 kbps AAC，體積極小",
                Adjusted(b, new() { [0] = v => v * 0.8, [1] = _ => 0.95 })),
            Opt("aud.mono", "speaker.wave.1.fill", "單聲道", "單聲道", "左右聲道合成一個"),
            Opt("aud.loud", "speaker.wave.3.fill", "響度統一", "響度統一", "音量拉到標準響度，不再忽大忽小"),
            Opt("aud.fast", null, "加速", "1.5 倍速", "整體加速，聽播客更快", big: "1.5×"),
            null, null, ZipOption, PathOption,
        };
        if (!Shell.Has("ffmpeg"))
            for (int i = 0; i <= 3; i++) { slots[i]!.Enabled = false; slots[i]!.Ammo = "未裝備"; slots[i]!.Note = Shell.InstallHint("ffmpeg"); }
        return new WheelPage("工具", slots);
    }

    static WheelPage DocConvert(string? current)
    {
        var t = DocTraits;
        return new WheelPage("格式轉換", new WheelOption?[]
        {
            Format("doc.to.pdf", "pdf", "PDF", "列印", "PDF", "排版固定，發給誰看都一樣", current, t),
            Format("doc.to.docx", "docx", "DOCX", "Word", "Word 文件", "最常見的可編輯文件", current, t),
            Format("doc.to.txt", "txt", "TXT", "純文字", "純文本", "只要文字，最乾淨", current, t),
            Format("doc.to.md", "md", "MD", "Markdown", "Markdown", "帶標題層級的純文本，適合餵給 AI", current, t),
            Format("doc.to.html", "html", "HTML", "網頁", "HTML 網頁", "瀏覽器直接開啟", current, t),
            Format("doc.to.rtf", "rtf", "RTF", "富文本", "RTF", "保留基本格式的文本", current, t),
            Format("doc.to.odt", "odt", "ODT", "開源", "ODT", "LibreOffice / WPS 的開放格式", current, t),
            Format("doc.to.doc", "doc", "DOC", "舊版", "舊版 Word", "相容老版本 Office", current, t),
        });
    }

    static WheelPage DocTools(bool word)
    {
        var lieLow = Strip("doc.strip", "抹掉作者、修改人和公司名");
        if (!word)
        {
            lieLow.Enabled = false;
            lieLow.Note = "只有 Word（.docx）文件會帶作者資訊";
        }
        return new WheelPage("工具", new WheelOption?[]
        {
            Opt("doc.count", "textformat.123", "字數", "字數統計", "數一數一共多少字"),
            null,
            Opt("doc.copy", "doc.on.clipboard", "複製全文", "複製全文", "把文字全部複製到剪貼簿"),
            null, lieLow, null, ZipOption, PathOption,
        });
    }

    public static WheelOption ZipOption => Opt("gen.zip", "doc.zipper", "壓縮包", "打包 ZIP", "打包成 .zip 壓縮包");
    public static WheelOption PathOption => Opt("gen.path", "link", "複製路徑", "複製路徑", "把檔案路徑複製到剪貼簿");

    static WheelPage GenericPage(IReadOnlyList<string> files)
    {
        var sha = Opt("gen.sha", "number", "SHA-256", "SHA-256", "算出校驗值並複製");
        if (files.Any(Directory.Exists))
        {
            sha.Enabled = false;
            sha.Note = "資料夾算不了校驗值";
        }
        return new WheelPage("通用", new WheelOption?[]
        {
            ZipOption, null,
            PathOption, null,
            Opt("gen.name", "character.cursor.ibeam", "複製檔名", "複製檔名", "把檔名複製到剪貼簿"),
            null,
            sha, null,
        });
    }
}
