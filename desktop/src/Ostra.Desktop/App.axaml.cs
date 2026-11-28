using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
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
            Books books = Books.Open(DatabasePath);
            var vm = new MainViewModel(books, DatabasePath);
            var phones = SyncServer.For(books, Path.GetDirectoryName(Path.GetFullPath(DatabasePath))!);
            vm.UsePhoneServer(phones);
            vm.StartHintsIfNew();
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
