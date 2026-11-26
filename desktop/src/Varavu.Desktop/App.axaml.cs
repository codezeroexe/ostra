using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Varavu.Core;
using Varavu.ViewModels;

namespace Varavu.Desktop;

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
            desktop.MainWindow = new MainWindow { DataContext = vm };
            desktop.Exit += (_, _) => books.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
