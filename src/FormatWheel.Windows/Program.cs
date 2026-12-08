using System.Windows;

namespace FormatWheel.Win;

static class Program
{
    const string MutexName = @"Local\FormatWheel.Instance";
    const string PreviewEvent = @"Local\FormatWheel.Preview";
    const string ShowEvent = @"Local\FormatWheel.Show";

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--selftest")
        {
            Platform.ToolsDir = App.FindTools();
            PlatformWin.Install();
            return SelfTest.Run(args);
        }

        var preview = args.Any(a => a.Equals("--preview", StringComparison.OrdinalIgnoreCase));
        using var mutex = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            // Already running: ask that instance to show the demo wheel.
            try
            {
                using var signal = EventWaitHandle.OpenExisting(preview ? PreviewEvent : ShowEvent);
                signal.Set();
            }
            catch { }
            return 0;
        }

        Platform.ToolsDir = App.FindTools();
        PlatformWin.Install();
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);

        var wpf = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        wpf.DispatcherUnhandledException += (_, e) =>
        {
            Log.Write($"unhandled: {e.Exception}");
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"fatal: {e.ExceptionObject}");
        var app = new App();

        using var previewSignal = new EventWaitHandle(false, EventResetMode.AutoReset, PreviewEvent);
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
        var listener = new Thread(() =>
        {
            while (true)
            {
                var which = WaitHandle.WaitAny(new WaitHandle[] { previewSignal, showSignal });
                wpf.Dispatcher.BeginInvoke(which == 0 ? app.Preview : app.ShowDemo);
            }
        }) { IsBackground = true, Name = "instance-signal" };
        listener.Start();

        wpf.Startup += (_, _) => app.Start(preview);
        return wpf.Run();
    }
}
