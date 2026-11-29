using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Ostra.Core;
using Ostra.Core.Sync;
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
            Books books = Books.Open(DatabasePath);
            var sync = new PhoneSync(DatabasePath);
            var vm = new MainViewModel(books, DatabasePath, sync, a => Dispatcher.UIThread.Post(a));
            desktop.MainWindow = new MainWindow { DataContext = vm };
            vm.Phone.StartIfEnabled();
            desktop.Exit += (_, _) =>
            {
                sync.Dispose();
                books.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
