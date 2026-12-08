using System.Text;
using System.Windows;

namespace FormatWheel.Win;

/// Hidden test mode for the real machine, with the Windows platform hooks installed (OCR, HEIC, clipboard):
///   FormatWheel.exe --selftest out.txt ctx files…
///   FormatWheel.exe --selftest out.txt run <id> files…
///   FormatWheel.exe --selftest out.txt clip        (prints the clipboard text)
static class SelfTest
{
    public static int Run(string[] args)
    {
        var outPath = args[1];
        var sb = new StringBuilder();
        var wpf = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        wpf.Startup += async (_, _) =>
        {
            try { await Body(args[2..], sb); }
            catch (Exception e) { sb.AppendLine("CRASH " + e); }
            File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
            wpf.Shutdown();
        };
        return wpf.Run();
    }

    static async Task Body(string[] args, StringBuilder sb)
    {
        switch (args[0])
        {
            case "ctx":
            {
                var ctx = Catalog.Context(args[1..]);
                sb.AppendLine($"{ctx.Kind} | {ctx.Headline} | {ctx.Summary}");
                foreach (var p in ctx.Pages)
                {
                    sb.AppendLine($"== {p.Name}");
                    foreach (var s in p.Slots)
                        sb.AppendLine(s == null ? "   (空)" : $"   {s.Id,-18} {s.Title,-10} {(s.Enabled ? "" : "✗ " + s.Note)}");
                }
                break;
            }
            case "run":
            {
                var id = args[1];
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var r = await Task.Run(() => Engine.Run(id, id, args[2..], _ => { }));
                    sb.AppendLine($"OK {id} {sw.ElapsedMilliseconds}ms | {r.Detail}");
                    foreach (var o in r.Outputs) sb.AppendLine("  → " + o);
                }
                catch (Exception e)
                {
                    sb.AppendLine($"FAIL {id} {sw.ElapsedMilliseconds}ms: {Engine.Friendly(e).Message}");
                    if (e is not FWError) sb.AppendLine(e.ToString());
                }
                break;
            }
            case "hud":
            {
                // hud <id> <file> [wanted]: runs one option through the real HUDs and grabs the screen along the way.
                var app = new App();
                app.Start(false);
                var context = Catalog.Context(new[] { args[2] });
                var option = context.Pages.SelectMany(p => p.Slots).First(s => s?.Id == args[1])!;
                var wanted = args.Length > 3 ? new Wanted(int.Parse(args[3]), new[] { "GPS 定位", "iPhone 15 Pro", "拍攝時間" }) : null;
                var dir = Path.GetDirectoryName(Path.GetFullPath(args[2]))!;
                Runner.Run(app, option, new[] { args[2] }, Monitor.Primary(), wanted);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                foreach (var t in new[] { 0.5, 1.0, 1.6, 2.6, 4.0 })
                {
                    var wait = t - clock.Elapsed.TotalSeconds;
                    if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait));
                    Grab(Path.Combine(dir, $"_hud_{t:0.0}.png"));
                }
                sb.AppendLine("hud done");
                break;
            }
            case "perf":
            {
                // perf: opens the demo wheel and circles a fake cursor over the slots for 4 seconds.
                var app = new App();
                app.Start(false);
                var m = Monitor.Primary();
                var cx = m.Bounds.Left + m.Bounds.Width / 2;
                var cy = m.Bounds.Top + m.Bounds.Height / 2;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                OverlayWindow.TestCursor = () =>
                {
                    var a = clock.Elapsed.TotalSeconds * 2.2;
                    var r = 260 * m.Scale;
                    return new Native.POINT { X = cx + (int)(Math.Cos(a) * r), Y = cy + (int)(Math.Sin(a) * r) };
                };
                await Task.Delay(1500); // the resident app has long been idle by the time someone presses Shift
                for (int round = 0; round < 2; round++)
                {
                    if (args.Length > 1) app.OpenClick(args[1..]); else app.ShowDemo();
                    await Task.Delay(1500);
                    if (round == 0) Grab(Path.Combine(args.Length > 1 ? Path.GetDirectoryName(Path.GetFullPath(args[1]))! : Path.GetTempPath(), "_perf_wheel.png"));
                    await Task.Delay(1500);
                    app.CloseOverlay();
                    await Task.Delay(500);
                }
                sb.AppendLine("perf done");
                break;
            }
            case "clip":
                sb.AppendLine(Clipboard.ContainsText() ? Clipboard.GetText() : "(no text)");
                break;
        }
    }

    /// Primary screen including layered (transparent) windows, which need CAPTUREBLT.
    static void Grab(string path)
    {
        var m = Monitor.Primary();
        using var bmp = new System.Drawing.Bitmap(m.Bounds.Width, m.Bounds.Height);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            var dst = g.GetHdc();
            var src = GetDC(IntPtr.Zero);
            BitBlt(dst, 0, 0, bmp.Width, bmp.Height, src, m.Bounds.Left, m.Bounds.Top, 0x00CC0020 | 0x40000000);
            ReleaseDC(IntPtr.Zero, src);
            g.ReleaseHdc(dst);
        }
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
}
