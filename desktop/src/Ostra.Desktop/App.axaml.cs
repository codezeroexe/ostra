using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Ostra.Core;
using Ostra.ViewModels;

namespace Ostra.Desktop;

public partial class App : Application
{
    public static string DatabasePath { get; set; } = Books.DefaultPath;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            CrashLog.WatchScreen(() => desktop.MainWindow);

            // A slow job waits long enough for its busy card to be drawn first.
            PageViewModel.Defer = work => DispatcherTimer.RunOnce(work, TimeSpan.FromMilliseconds(80));

            if (OpenBooks(desktop, out Window? main) is null)
            {
                desktop.MainWindow = main;
            }
            else
            {
                StartupWindow? startup = null;
                startup = new StartupWindow(DatabasePath, () =>
                {
                    string? problem = OpenBooks(desktop, out Window? opened);
                    if (problem is null)
                    {
                        desktop.MainWindow = opened;
                        opened!.Show();
                        startup!.Close();
                    }

                    return problem;
                });
                desktop.MainWindow = startup;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Opens the books and builds the window; returns what went wrong, or null.</summary>
    private static string? OpenBooks(IClassicDesktopStyleApplicationLifetime desktop, out Window? window)
    {
        window = null;
        Books books;
        try
        {
            books = Books.Open(DatabasePath);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return ex.Message;
        }

        var vm = new MainViewModel(books, DatabasePath);
        var phones = SyncServer.For(books, Path.GetDirectoryName(Path.GetFullPath(DatabasePath))!);
        vm.UsePhoneServer(phones);
        vm.StartHintsIfNew();
        window = new MainWindow { DataContext = vm };
        AutoBackup(books, onlyIfMissing: true);
        desktop.Exit += (_, _) =>
        {
            phones.Dispose();
            AutoBackup(books, onlyIfMissing: false);
            books.Dispose();
        };
        return null;
    }

    /// <summary>The dated copy beside the books. A failure is logged and never stops Ostra opening or closing.</summary>
    private static void AutoBackup(Books books, bool onlyIfMissing)
    {
        try
        {
            books.AutoBackup(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(DatabasePath))!, "backups"), onlyIfMissing);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CrashLog.Write(ex, "backup");
        }
    }
}
