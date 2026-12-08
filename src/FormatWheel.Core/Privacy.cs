using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using PdfSharp.Pdf.IO;

namespace FormatWheel;

/// GTA-style wanted level for a file: how much of it can be traced back to you.
public sealed record Wanted(int Level = 0, IReadOnlyList<string>? Reasons = null)
{
    public IReadOnlyList<string> Reasons { get; init; } = Reasons ?? Array.Empty<string>();
}

public static class Privacy
{
    // MARK: - Scanning

    public static async Task<Wanted> Scan(IReadOnlyList<string> files)
    {
        var worst = new Wanted();
        int flagged = 0;
        foreach (var path in files.Take(24))
        {
            var found = await Scan(path);
            if (found.Level > 0) flagged++;
            if (found.Level > worst.Level) worst = found;
        }
        if (flagged > 1) worst = worst with { Reasons = worst.Reasons.Append($"{flagged} 個檔案留有痕跡").ToList() };
        return worst;
    }

    public static async Task<Wanted> Scan(string path)
    {
        Wanted found;
        try
        {
            found = FileKinds.Of(path) switch
            {
                FileKind.Image => Image(path),
                FileKind.Video => await Video(path),
                FileKind.Pdf => Pdf(path),
                FileKind.Document => Out.Ext(path).Equals("docx", StringComparison.OrdinalIgnoreCase) ? Docx(path) : new Wanted(),
                _ => new Wanted(),
            };
        }
        catch { found = new Wanted(); }
        return found with { Level = Math.Min(found.Level, 5) };
    }

    static string? NonEmpty(string? s)
    {
        var t = s?.Trim().Trim('\0');
        return string.IsNullOrEmpty(t) ? null : t;
    }

    static string Prefix(string s, int n) => s.Length > n ? s[..n] : s;

    public static Wanted Image(string path)
    {
        IReadOnlyList<MetadataExtractor.Directory> dirs;
        try { dirs = ImageMetadataReader.ReadMetadata(path); }
        catch { return new Wanted(); }
        int level = 0;
        var reasons = new List<string>();
        var gps = dirs.OfType<GpsDirectory>().FirstOrDefault();
        if (gps != null && gps.ContainsTag(GpsDirectory.TagLatitude))
        {
            level += 2;
            reasons.Add("GPS 定位");
        }
        var ifd0 = dirs.OfType<ExifIfd0Directory>().FirstOrDefault();
        var sub = dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var model = NonEmpty(ifd0?.GetDescription(ExifDirectoryBase.TagModel)) ?? NonEmpty(sub?.GetDescription(ExifDirectoryBase.TagLensModel));
        if (model != null)
        {
            level += 1;
            reasons.Add(Prefix(model, 24));
        }
        if (sub != null && sub.ContainsTag(ExifDirectoryBase.TagDateTimeOriginal))
        {
            level += 1;
            reasons.Add("拍攝時間");
        }
        if (NonEmpty(sub?.GetDescription(ExifDirectoryBase.TagBodySerialNumber)) != null || NonEmpty(sub?.GetDescription(ExifDirectoryBase.TagCameraOwnerName)) != null
            || NonEmpty(ifd0?.GetDescription(ExifDirectoryBase.TagArtist)) != null)
        {
            level += 1;
            reasons.Add("機身序列號 / 作者");
        }
        return new Wanted(level, reasons);
    }

    /// Tags as ffprobe sees them (iPhone, Android, MKV and ffmpeg output alike).
    public static async Task<Wanted> Video(string path)
    {
        var probe = Shell.Find("ffprobe");
        if (probe == null) return new Wanted();
        string output;
        try { output = await Shell.Run(probe, new[] { "-v", "error", "-show_entries", "format_tags:stream_tags", "-of", "default=nw=1", path }); }
        catch { return new Wanted(); }
        var tags = new Dictionary<string, string>();
        foreach (var line in output.Split('\n'))
        {
            if (!line.StartsWith("TAG:")) continue;
            var eq = line.IndexOf('=');
            if (eq < 0) continue;
            tags[line[4..eq].ToLowerInvariant()] = line[(eq + 1)..].Trim();
        }
        int level = 0;
        var reasons = new List<string>();
        if (tags.Keys.Any(k => k.Contains("location") || k == "©xyz"))
        {
            level += 2;
            reasons.Add("GPS 定位");
        }
        var model = tags.FirstOrDefault(kv => kv.Key.EndsWith("model")).Value;
        if (!string.IsNullOrEmpty(model))
        {
            level += 1;
            reasons.Add(Prefix(model, 24));
        }
        // creation_time exists in almost every file; only a camera capture date counts.
        if (tags.ContainsKey("com.apple.quicktime.creationdate"))
        {
            level += 1;
            reasons.Add("拍攝時間");
        }
        return new Wanted(level, reasons);
    }

    public static Wanted Pdf(string path)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(path);
        var info = doc.Information;
        int level = 0;
        var reasons = new List<string>();
        if (NonEmpty(info.Author) is { } author)
        {
            level += 2;
            reasons.Add($"作者：{Prefix(author, 16)}");
        }
        if (NonEmpty(info.Creator) != null)
        {
            level += 1;
            reasons.Add("製作軟體");
        }
        if (NonEmpty(info.Keywords) != null || NonEmpty(info.Subject) != null)
        {
            level += 1;
            reasons.Add("主題 / 關鍵詞");
        }
        // Dates are left out on purpose: saving any PDF stamps a fresh one, so they aren't a trail.
        return new Wanted(level, reasons);
    }

    static string? ReadEntry(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        if (entry == null) return null;
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static Wanted Docx(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var core = ReadEntry(zip, "docProps/core.xml");
        if (core == null) return new Wanted();
        int level = 0;
        var reasons = new List<string>();
        var creator = Tag("dc:creator", core);
        if (creator != null)
        {
            level += 2;
            reasons.Add($"作者：{Prefix(creator, 16)}");
        }
        if (Tag("cp:lastModifiedBy", core) is { } editor && editor != creator)
        {
            level += 1;
            reasons.Add($"修改人：{Prefix(editor, 16)}");
        }
        if (Tag("Company", ReadEntry(zip, "docProps/app.xml") ?? "") != null)
        {
            level += 1;
            reasons.Add("公司名");
        }
        // The creation date is left out: Word rejects a blanked date, so 去隱私 can't clear it.
        return new Wanted(level, reasons);
    }

    static string? Tag(string name, string xml)
    {
        var m = Regex.Match(xml, $"<{Regex.Escape(name)}[^>]*>[^<]*</{Regex.Escape(name)}>");
        if (!m.Success) return null;
        return NonEmpty(System.Net.WebUtility.HtmlDecode(Regex.Replace(m.Value, "<[^>]+>", "")));
    }

    // MARK: - Lying low (去隱私)

    public const string EvadedNote = "已甩掉警察：定位、裝置和作者資訊都抹掉了";

    /// Videos: re-wrap without re-encoding and without metadata (location, device, dates).
    public static async Task<OpResult> StripVideo(string path, ProgressFn progress)
    {
        var ext = Out.Ext(path).ToLowerInvariant();
        var output = Out.Url(path, ext.Length == 0 ? "mp4" : ext, "去隱私");
        await MediaOps.Ff(path, new[] { "-map", "0", "-map_metadata", "-1", "-map_metadata:s", "-1", "-map_chapters", "-1", "-c", "copy" },
                          output, progress: progress);
        return new OpResult(output, EvadedNote);
    }

    public static OpResult StripPdf(string path)
    {
        using var doc = PdfOps.Open(path, PdfDocumentOpenMode.Modify);
        foreach (var key in new[] { "/Author", "/Creator", "/Producer", "/Subject", "/Keywords", "/CreationDate", "/ModDate", "/Title" }
                     .Where(k => k != "/Title"))
            doc.Info.Elements.Remove(key);
        // XMP carries the same fields again.
        doc.Internals.Catalog.Elements.Remove("/Metadata");
        doc.Info.Creator = "";
        doc.Info.Author = "";
        var output = Out.Url(path, "pdf", "去隱私");
        doc.Save(output);
        return new OpResult(output, EvadedNote);
    }

    /// Word: blanks the author fields in docProps/core.xml and app.xml inside a copy of the file.
    public static OpResult StripDocx(string path)
    {
        var output = Out.Url(path, "docx", "去隱私");
        File.Copy(path, output);
        try
        {
            var fields = new Dictionary<string, string[]>
            {
                ["docProps/core.xml"] = new[] { "dc:creator", "cp:lastModifiedBy", "cp:keywords", "dc:description", "dc:subject", "cp:category" },
                ["docProps/app.xml"] = new[] { "Company", "Manager", "Template" },
            };
            int changed = 0;
            using (var zip = ZipFile.Open(output, ZipArchiveMode.Update))
            {
                foreach (var (file, names) in fields)
                {
                    var xml = ReadEntry(zip, file);
                    if (string.IsNullOrEmpty(xml)) continue;
                    var cleaned = xml;
                    foreach (var name in names)
                        cleaned = Regex.Replace(cleaned, $"<{Regex.Escape(name)}([^>]*)>[^<]*</{Regex.Escape(name)}>", $"<{name}$1></{name}>");
                    zip.GetEntry(file)!.Delete();
                    var entry = zip.CreateEntry(file, CompressionLevel.Optimal);
                    using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false))) w.Write(cleaned);
                    changed++;
                }
            }
            if (changed == 0) throw new FWError("這個文件裡沒有作者資訊");
        }
        catch
        {
            Out.TryDelete(output);
            throw;
        }
        return new OpResult(output, EvadedNote);
    }
}
