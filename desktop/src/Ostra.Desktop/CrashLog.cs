using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Ostra.Desktop;

/// <summary>Errors nothing else caught, one file a day in %LOCALAPPDATA%\Ostra\logs. Keeps the newest ten days.</summary>
internal static class CrashLog
{
    private static readonly object Gate = new();
    private const int Keep = 10;
    private static bool _showing;

    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ostra", "logs");

    /// <summary>Never throws: a failure to log must not cause a second crash.</summary>
    public static void Write(Exception? error, string source)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                DateTime now = DateTime.Now;
                File.AppendAllText(
                    Path.Combine(Folder, $"ostra-{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.log"),
                    $"{now.ToString("O", CultureInfo.InvariantCulture)} [{source}] Ostra {typeof(CrashLog).Assembly.GetName().Version}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}");
                // Only files with this class's own names, in its own folder.
                foreach (string old in Directory.GetFiles(Folder, "ostra-*.log")
                    .Where(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"^ostra-\d{4}-\d{2}-\d{2}\.log$"))
                    .OrderByDescending(f => f, StringComparer.Ordinal)
                    .Skip(Keep))
                {
                    File.Delete(old);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
    }

    /// <summary>Catches errors from background threads and tasks. Call once, before the app starts.</summary>
    public static void WatchProcess()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write(e.ExceptionObject as Exception, "process");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write(e.Exception, "task");
            e.SetObserved();
        };
    }

    /// <summary>Catches errors on the screen thread, says so, and keeps the app open.</summary>
    public static void WatchScreen(Func<Window?> owner) =>
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Write(e.Exception, "screen");
            if (e.Exception is not OutOfMemoryException && owner() is { IsVisible: true } window)
            {
                e.Handled = true;
                Show(window);
            }
        };

    private static void Show(Window owner)
    {
        // An error raised by every redraw must not stack up boxes.
        if (_showing)
        {
            return;
        }

        _showing = true;
        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        var box = new Window
        {
            Title = "Ostra",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(24),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "Something went wrong", FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = "Details were saved in " + Folder, TextWrapping = TextWrapping.Wrap },
                    close,
                },
            },
        };
        close.Click += (_, _) => box.Close();
        box.Closed += (_, _) => _showing = false;
        box.ShowDialog(owner);
    }
}
