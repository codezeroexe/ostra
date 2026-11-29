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
        desktop.Exit += (_, _) =>
        {
            phones.Dispose();
            books.Dispose();
        };
        return null;
    }
}
