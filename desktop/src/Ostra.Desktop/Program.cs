using Avalonia;
using Ostra.Core;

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
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
