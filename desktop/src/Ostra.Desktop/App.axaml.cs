using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Ostra.Core;
using Ostra.Core.Services;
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
            var vm = new MainViewModel(books, DatabasePath);
            // Phone requests are answered on the UI thread: the books have a single database connection.
            var phones = new SyncServer(
                (method, path, bearer, body) => Dispatcher.UIThread.InvokeAsync(
                    () => SyncApi.Handle(books, Environment.MachineName, method, path, bearer, body)).GetTask(),
                Path.GetDirectoryName(Path.GetFullPath(DatabasePath))!);
            vm.UsePhoneServer(phones);
            desktop.MainWindow = new MainWindow { DataContext = vm };
            desktop.Exit += (_, _) =>
            {
                phones.Dispose();
                books.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
