using System.IO.Compression;
using System.Security.Cryptography;

namespace FormatWheel;

public sealed class RunSummary
{
    public List<string> Outputs { get; init; } = new();
    public string Title { get; init; } = "";
    public string Detail { get; set; } = "";
    /// Display name of the folder the results went to ("桌面", "下載"…).
    public string? Saved => Outputs.Count > 0 ? Out.SavedIn(Outputs[0]) : null;
}

public static class Engine
{
    /// Runs one wheel option over the dragged files.
    public static async Task<RunSummary> Run(string id, string label, IReadOnlyList<string> files, ProgressFn progress)
    {
        var name = files.Count == 1 ? Path.GetFileName(files[0].TrimEnd('\\', '/')) : $"{files.Count} 個檔案";
        var title = $"{name}  →  {label}";

        // Actions that take the whole selection at once.
        if (id == "pdf.merge" || (id == "img.to.pdf" && files.Count > 1))
        {
            var merged = await Task.Run(() => PdfOps.Merge(files));
            return new RunSummary { Outputs = { merged }, Title = title, Detail = $"{Path.GetFileName(merged)} · {Fmt.Bytes(Fmt.Size(merged))} · 存到「{Out.SavedIn(merged)}」" };
        }
        switch (id)
        {
            case "gen.zip":
                var zip = await Task.Run(() => GenericOps.Zip(files));
                return new RunSummary { Outputs = { zip }, Title = title, Detail = $"{Path.GetFileName(zip)} · {Fmt.Bytes(Fmt.Size(zip))} · 存到「{Out.SavedIn(zip)}」" };
            case "gen.path":
                Platform.SetClipboard(string.Join("\n", files));
                return new RunSummary { Title = title, Detail = files.Count == 1 ? files[0] : $"{files.Count} 條路徑已複製" };
            case "gen.name":
                Platform.SetClipboard(string.Join("\n", files.Select(f => Path.GetFileName(f.TrimEnd('\\', '/')))));
                return new RunSummary { Title = title, Detail = "已複製到剪貼簿" };
        }

        var kind = Catalog.Context(files).Kind;
        var targets = files.Where(f => FileKinds.Of(f) == kind || id.StartsWith("gen.")).ToList();
        var outputs = new List<string>();
        var notes = new List<string>();
        var clips = new List<string>();
        var failures = new List<Exception>();
        long before = 0, after = 0;
        for (int n = 0; n < targets.Count; n++)
        {
            var file = targets[n];
            int index = n;
            ProgressFn step = p => progress((index + p) / targets.Count);
            try
            {
                var result = await RunOne(id, file, step);
                outputs.AddRange(result.Outputs);
                if (result.Note != null) notes.Add(result.Note);
                if (result.Clip != null) clips.Add(result.Clip);
                before += Fmt.Size(file);
                after += result.Outputs.Sum(Fmt.Size);
            }
            catch (Exception e)
            {
                Log.Write($"run: {id} failed on {file}: {e}");
                failures.Add(e);
            }
        }
        if (outputs.Count == 0 && notes.Count == 0 && clips.Count == 0)
            throw failures.FirstOrDefault() is { } first ? Friendly(first) : new FWError("沒有可以處理的檔案");
        if (clips.Count > 0) Platform.SetClipboard(string.Join("\n\n", clips));

        var detail = new List<string>();
        if (outputs.Count > 0 && after > 0 && !id.StartsWith("gen.")) detail.Add($"{Fmt.Bytes(before)} → {Fmt.Bytes(after)}");
        if (targets.Count == 1 && notes.Count > 0) detail.Add(notes[0]);
        else if (notes.Count > 0 && id.EndsWith("compress"))
        {
            var saved = (int)((1 - (double)after / Math.Max(before, 1)) * 100);
            detail.Add($"體積 -{saved}%");
        }
        else if (clips.Count > 0) detail.Add("文字已複製到剪貼簿");
        if (failures.Count > 0) detail.Add($"{failures.Count} 個失敗：{Friendly(failures[0]).Message}");
        var summary = new RunSummary { Outputs = outputs, Title = title };
        if (summary.Saved is { } where) detail.Add($"存到「{where}」");
        summary.Detail = string.Join(" · ", detail);
        return summary;
    }

    /// Keeps error banners readable: library exceptions become one short Chinese line.
    public static Exception Friendly(Exception e) => e switch
    {
        FWError => e,
        UnauthorizedAccessException => new FWError("沒有權限寫入這個資料夾"),
        IOException io when io.HResult == unchecked((int)0x80070020) => new FWError("檔案正被其他程式使用"),
        _ => new FWError(e.Message.Length > 140 ? e.Message[..140] : e.Message),
    };

    public static async Task<OpResult> RunOne(string id, string file, ProgressFn progress)
    {
        var parts = id.Split('.');
        if (parts.Length < 2) throw new FWError($"未知操作 {id}");
        string? target = parts.Length == 3 && parts[1] == "to" ? parts[2] : null;

        switch (parts[0])
        {
            case "img":
                if (target != null) return await ImageOps.Convert(file, target);
                switch (id)
                {
                    case "img.compress": return await ImageOps.Compress(file);
                    case "img.half": return await ImageOps.Half(file);
                    case "img.cutout": return await ImageOps.Cutout(file);
                    case "img.ocr": return await ImageOps.Ocr(file);
                    case "img.mono": return await ImageOps.Mono(file);
                    case "img.rotate": return await ImageOps.Rotate(file);
                    case "img.strip": return await ImageOps.Strip(file);
                    case "img.backdrop": return await ImageOps.Backdrop(file);
                }
                break;
            case "pdf":
                switch (id)
                {
                    case "pdf.to.png": return await PdfOps.ToImages(file, "png", progress);
                    case "pdf.to.jpg": return await PdfOps.ToImages(file, "jpg", progress);
                    case "pdf.to.long": return await PdfOps.LongImage(file, progress);
                    case "pdf.compress": return await Task.Run(() => PdfOps.Compress(file));
                    case "pdf.split": return await Task.Run(() => PdfOps.Split(file));
                    case "pdf.rotate": return await Task.Run(() => PdfOps.Rotate(file));
                    case "pdf.mono": return await PdfOps.Mono(file, progress);
                    case "pdf.ocr": return await PdfOps.Ocr(file, progress);
                    case "pdf.strip": return await Task.Run(() => Privacy.StripPdf(file));
                    default:
                        if (target != null) return await PdfOps.ToText(file, target);
                        break;
                }
                break;
            case "vid":
                if (id == "vid.strip") return await Privacy.StripVideo(file, progress);
                return await MediaOps.Video(id, file, progress);
            case "aud":
                return await MediaOps.Audio(id, file, progress);
            case "doc":
                if (target != null) return await DocOps.Convert(file, target);
                switch (id)
                {
                    case "doc.count": return await DocOps.Count(file);
                    case "doc.copy": return await DocOps.Copy(file);
                    case "doc.strip": return await Task.Run(() => Privacy.StripDocx(file));
                }
                break;
            case "gen":
                if (id == "gen.sha") return await Task.Run(() => GenericOps.Sha256(file));
                break;
        }
        throw new FWError($"未知操作 {id}");
    }
}

public static class GenericOps
{
    public static string Zip(IReadOnlyList<string> files)
    {
        var first = files.FirstOrDefault() ?? throw new FWError("沒有檔案");
        if (files.Count == 1)
        {
            var single = Out.Url(first, "zip");
            using var archive = ZipFile.Open(single, ZipArchiveMode.Create, System.Text.Encoding.UTF8);
            AddEntry(archive, first, Path.GetFileName(first.TrimEnd('\\', '/')));
            return single;
        }
        var outPath = Out.Unique(Out.Dir(first), $"歸檔 {files.Count} 項", "zip");
        using (var archive = ZipFile.Open(outPath, ZipArchiveMode.Create, System.Text.Encoding.UTF8))
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var baseName = Out.BaseName(file);
                var ext = Directory.Exists(file) ? "" : Out.Ext(file);
                var dot = ext.Length > 0 ? "." + ext : "";
                var name = baseName + dot;
                int n = 2;
                while (!used.Add(name)) name = $"{baseName} {n++}{dot}";
                AddEntry(archive, file, "歸檔/" + name);
            }
        }
        return outPath;
    }

    static void AddEntry(ZipArchive archive, string path, string entryName)
    {
        if (Directory.Exists(path))
        {
            var root = Path.GetFullPath(path);
            archive.CreateEntry(entryName.TrimEnd('/') + "/");
            foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, entry).Replace('\\', '/');
                if (Directory.Exists(entry)) archive.CreateEntry($"{entryName}/{rel}/");
                else archive.CreateEntryFromFile(entry, $"{entryName}/{rel}", CompressionLevel.Optimal);
            }
        }
        else
        {
            archive.CreateEntryFromFile(path, entryName, CompressionLevel.Optimal);
        }
    }

    public static OpResult Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        var hex = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        return new OpResult { Note = $"SHA-256 {hex[..12]}… 已複製", Clip = hex };
    }
}
