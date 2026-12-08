using System.Diagnostics;
using System.Text;

namespace FormatWheel;

public sealed class FWError : Exception
{
    public FWError(string message) : base(message) { }
}

public delegate void ProgressFn(double fraction);

/// What one action produced for one input file.
public sealed class OpResult
{
    public List<string> Outputs { get; init; } = new();
    public string? Note { get; init; }
    /// Text to put on the clipboard once the whole batch is done.
    public string? Clip { get; init; }

    public OpResult() { }
    public OpResult(string output, string? note = null, string? clip = null) { Outputs = new() { output }; Note = note; Clip = clip; }
}

/// Things only the host OS can do. The Windows app fills these in; tests leave the defaults.
public static class Platform
{
    public static Action<string> SetClipboard { get; set; } = _ => { };
    /// Localised folder name ("桌面", "下載"…).
    public static Func<string, string> DisplayName { get; set; } = path =>
    {
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrEmpty(name) ? path : name;
    };
    /// Recognises text in an encoded image (PNG bytes). Null means OCR isn't available.
    public static Func<byte[], Task<string>>? RecognizeText { get; set; }
    /// Writes PNG bytes as HEIC at a quality (0–100) with the OS encoder. Null when there is none.
    public static Func<byte[], string, int, Task>? EncodeHeic { get; set; }
    public static string DataDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FormatWheel");
    public static string ToolsDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "Tools");
    public static bool IsWindows => OperatingSystem.IsWindows();
}

public static class Fmt
{
    /// Like macOS ByteCountFormatter(.file): decimal units, KB whole, MB one decimal, GB two.
    public static string Bytes(long n)
    {
        if (n < 1000) return n == 0 ? "0 KB" : $"{n} 位元組";
        double kb = n / 1000.0;
        if (kb < 1000) return $"{Math.Round(kb):0} KB";
        double mb = kb / 1000.0;
        if (mb < 1000) return $"{mb:0.#} MB";
        double gb = mb / 1000.0;
        return $"{gb:0.##} GB";
    }

    public static long Size(string path)
    {
        try
        {
            if (Directory.Exists(path))
                return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => { try { return f.Length; } catch { return 0L; } });
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch { return 0; }
    }

    public static string Count(int n) => n.ToString("N0");
}

/// Where results go: next to the source file, never overwriting anything.
public static class Out
{
    public static string Dir(string source)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(source)) ?? ".";
        if (IsWritable(dir)) return dir;
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return Directory.Exists(downloads) ? downloads : Path.GetTempPath();
    }

    static bool IsWritable(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, ".fw-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch { return false; }
    }

    public static string BaseName(string path) => Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/'));
    public static string Ext(string path) => Path.GetExtension(path).TrimStart('.');

    public static string Url(string source, string ext, string? suffix = null)
    {
        var b = BaseName(source) + (suffix != null ? " " + suffix : "");
        return Unique(Dir(source), b, ext);
    }

    public static string Unique(string dir, string baseName, string ext)
    {
        var dot = string.IsNullOrEmpty(ext) ? "" : "." + ext;
        var candidate = Path.Combine(dir, baseName + dot);
        int n = 2;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            candidate = Path.Combine(dir, $"{baseName} {n}{dot}");
            n++;
        }
        return candidate;
    }

    public static string Folder(string source, string suffix)
    {
        var path = Unique(Dir(source), BaseName(source) + " " + suffix, "");
        Directory.CreateDirectory(path);
        return path;
    }

    public static string TempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "FormatWheel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    /// Display name of the folder a result went to.
    public static string SavedIn(string output) => Platform.DisplayName(Path.GetDirectoryName(output) ?? output);
}

/// External tools (ffmpeg, ffprobe, LibreOffice) ship in the Tools folder next to FormatWheel.exe.
public static class Shell
{
    static readonly Dictionary<string, string?> found = new();
    static readonly object gate = new();

    public static string? Find(string name)
    {
        lock (gate)
        {
            if (found.TryGetValue(name, out var hit)) return hit;
            var candidates = new List<string>();
            var tools = Platform.ToolsDir;
            if (Platform.IsWindows)
            {
                if (name == "soffice")
                {
                    candidates.Add(Path.Combine(tools, "LibreOffice", "program", "soffice.com"));
                    candidates.Add(Path.Combine(tools, "LibreOffice", "program", "soffice.exe"));
                    var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                    candidates.Add(Path.Combine(pf, "LibreOffice", "program", "soffice.com"));
                }
                else
                {
                    candidates.Add(Path.Combine(tools, "ffmpeg", name + ".exe"));
                    candidates.Add(Path.Combine(tools, name + ".exe"));
                }
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                    candidates.Add(Path.Combine(dir.Trim(), name + ".exe"));
            }
            else
            {
                candidates.Add(Path.Combine(tools, name));
                if (name == "soffice") candidates.Add("/Applications/LibreOffice.app/Contents/MacOS/soffice");
                foreach (var dir in new[] { "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin" })
                    candidates.Add(Path.Combine(dir, name));
            }
            var path = candidates.FirstOrDefault(File.Exists);
            found[name] = path;
            return path;
        }
    }

    /// WebP/HEIC writing is built in (Magick.NET), so only the shipped executables can be missing.
    public static bool Has(string name) => name == "cwebp" || Find(name) != null;
    public static string? Ffmpeg => Find("ffmpeg");

    public static string InstallHint(string name)
    {
        var shown = name == "soffice" ? "LibreOffice" : name;
        return $"找不到 {shown}：請把整個 FormatWheel 資料夾（含 Tools）一起解壓縮";
    }

    /// Runs a tool to completion. `onLine` receives stdout line by line (used for ffmpeg progress).
    public static async Task<string> Run(string exe, IEnumerable<string> args, string? cwd = null, Action<string>? onLine = null,
                                         CancellationToken token = default)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (cwd != null) psi.WorkingDirectory = cwd;
        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new FWError($"無法執行 {exe}");
        }
        catch (Exception e) when (e is not FWError)
        {
            throw new FWError($"無法執行 {Path.GetFileName(exe)}：{e.Message}");
        }
        using var _ = process;
        process.StandardInput.Close();
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var outTask = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync()) != null)
            {
                stdout.AppendLine(line);
                onLine?.Invoke(line);
            }
        });
        var errTask = Task.Run(async () => stderr.Append(await process.StandardError.ReadToEndAsync()));
        await process.WaitForExitAsync(token);
        await Task.WhenAll(outTask, errTask);
        if (process.ExitCode != 0)
        {
            var tool = Path.GetFileNameWithoutExtension(exe);
            var last = stderr.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).LastOrDefault(s => s.Length > 0)
                       ?? $"退出碼 {process.ExitCode}";
            throw new FWError($"{tool} 出錯：{(last.Length > 140 ? last[..140] : last)}");
        }
        return stdout.ToString();
    }
}

/// A small rolling log, for figuring out what a drag did.
public static class Log
{
    static readonly object gate = new();
    public static string FilePath => Path.Combine(Platform.DataDir, "FormatWheel.log");

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}";
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Platform.DataDir);
                    var info = new FileInfo(FilePath);
                    if (info.Exists && info.Length > 512_000) info.Delete();
                    File.AppendAllText(FilePath, line, Encoding.UTF8);
                }
                catch { }
            }
        });
    }
}

public static class ListExt
{
    public static T? At<T>(this IReadOnlyList<T> list, int index) where T : class =>
        index >= 0 && index < list.Count ? list[index] : null;
    public static double? AtD(this IReadOnlyList<double> list, int index) =>
        index >= 0 && index < list.Count ? list[index] : null;
}
