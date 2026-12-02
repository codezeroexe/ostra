using Avalonia;
using Ostra.Core;
using Ostra.Core.Diagnostics;

namespace Ostra.Desktop;

internal static class Program
{
    /// <summary>Starts the app. Pass <c>--db path</c> to open a different ledger file.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        int i = Array.IndexOf(args, "--db");
        bool custom = i >= 0 && i + 1 < args.Length;
        if (!custom)
        {
            Books.MoveLegacyBooks(Books.LegacyPath, Books.DefaultPath);
        }

        App.DatabasePath = custom ? args[i + 1] : Books.DefaultPath;

        // Anything that would crash the app is written to the logs folder beside the books first.
        var log = new ErrorLog(ErrorLog.FolderFor(App.DatabasePath));
        ErrorLog.Current = log;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                log.Write("Crash", ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Write("Background task", e.Exception);
            e.SetObserved();
        };

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
