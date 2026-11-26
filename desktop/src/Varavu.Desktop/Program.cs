using Avalonia;
using Varavu.Core;

namespace Varavu.Desktop;

internal static class Program
{
    /// <summary>Starts the app. Pass <c>--db path</c> to open a different ledger file.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        int i = Array.IndexOf(args, "--db");
        App.DatabasePath = i >= 0 && i + 1 < args.Length ? args[i + 1] : Books.DefaultPath;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
