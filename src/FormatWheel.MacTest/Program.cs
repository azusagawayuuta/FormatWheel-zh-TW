using FormatWheel;

// Test harness on the Mac:  ctx <files…>  |  run <id> <files…>  |  scan <files…>
if (args.Length == 0) { Console.WriteLine("ctx|run|scan"); return; }
Platform.DataDir = Path.Combine(Path.GetTempPath(), "FormatWheelTest");
Directory.CreateDirectory(Platform.DataDir);
switch (args[0])
{
    case "ctx":
    {
        var ctx = Catalog.Context(args[1..]);
        Console.WriteLine($"{ctx.Kind} | {ctx.Headline} | {ctx.Summary}");
        foreach (var p in ctx.Pages)
        {
            Console.WriteLine($"== {p.Name}");
            foreach (var s in p.Slots)
                Console.WriteLine(s == null ? "   (空)" : $"   {s.Id,-18} {s.Big ?? s.Symbol,-8} {s.Title,-10} {(s.Enabled ? "" : "✗ " + s.Note)}");
        }
        break;
    }
    case "run":
    {
        var id = args[1];
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int last = -1;
            var r = await Engine.Run(id, id, args[2..], p =>
            {
                var pct = (int)(p * 100);
                if (pct / 25 != last / 25) { last = pct; Console.Error.Write($"{pct}% "); }
            });
            Console.WriteLine($"\nOK {id} {sw.ElapsedMilliseconds}ms | {r.Detail}");
            foreach (var o in r.Outputs) Console.WriteLine("  → " + o);
        }
        catch (Exception e)
        {
            Console.WriteLine($"\nFAIL {id}: {Engine.Friendly(e).Message}");
            if (e is not FWError || Environment.GetEnvironmentVariable("FW_TRACE") == "1") Console.WriteLine(e);
        }
        break;
    }
    case "letters": Debug.Letters(args[1]); break;
    case "snap":
    {
        // snap <out.png> [--hover n] [--page p] [--wanted n] [--weapons] [--crew c] [--size s] [--bg img] files…
        string? Flag(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var files = new List<string>();
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--weapons") continue;
            if (args[i].StartsWith("--")) { i++; continue; }
            files.Add(args[i]);
        }
        if (args.Contains("--weapons")) Settings.Shared.IconStyle = IconStyle.Weapons;
        if (Flag("--crew") is { } crew) Settings.Shared.Crew = Enum.Parse<Crew>(crew, true);
        if (Flag("--size") is { } size) Settings.Shared.WheelSize = Enum.Parse<WheelSize>(size, true);
        var wanted = files.Count > 0 ? Privacy.Image(files[0]) : new Wanted();
        if (Flag("--wanted") is { } lv) wanted = new Wanted(int.Parse(lv), new[] { "GPS 定位", "iPhone 15 Pro", "拍攝時間" });
        Snapshot.Wheel(args[1], files, Flag("--hover") is { } h ? int.Parse(h) : null, Flag("--page") is { } pg ? int.Parse(pg) : 0, Flag("--bg"), wanted);
        break;
    }
    case "banner":
        Snapshot.Banner(args[1], !args.Contains("--wasted"), "IMG_2049.HEIC  →  JPG", "2.4 MB → 1.1 MB · 已儲存在原檔案旁邊", null);
        break;
    case "busy":
        Snapshot.Busy(args[1], "正在處理 · 壓縮  42%（還有 1 個）");
        break;
    case "sounds": Sfx.Export(args[1]); break;
    case "icon": File.WriteAllBytes(args[1], Icons.AppPng(int.Parse(args[2]))); break;
    case "ico": File.WriteAllBytes(args[1], Icons.AppIco()); break;
    case "tray": File.WriteAllBytes(args[1], Icons.TrayPng(64, SkiaSharp.SKColors.White)); break;
    case "glyphs": Snapshot.Glyphs(args[1]); break;
    case "weapons": Snapshot.Weapons(args[1]); break;
    case "scan":
    {
        var w = await Privacy.Scan(args[1..]);
        Console.WriteLine($"★{w.Level} {string.Join(" / ", w.Reasons)}");
        break;
    }
}

static partial class Debug
{
    public static void Letters(string path)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(path);
        foreach (var l in doc.GetPage(1).Letters.Take(400))
            Console.WriteLine($"{l.Value} y={l.StartBaseLine.Y:F1} x={l.StartBaseLine.X:F1} ex={l.EndBaseLine.X:F1} sz={l.PointSize:F1} rect={l.GlyphRectangle.Bottom:F1}-{l.GlyphRectangle.Top:F1} font={l.FontName}");
    }
}
