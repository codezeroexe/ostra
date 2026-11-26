using Avalonia.Controls;
using Avalonia.Threading;
using Varavu.ViewModels;

namespace Varavu.Desktop;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(15) };

    public MainWindow()
    {
        InitializeComponent();
        _clock.Tick += (_, _) => (DataContext as MainViewModel)?.Tick();
        Opened += (_, _) =>
        {
            (DataContext as MainViewModel)?.SelectedPage.Refresh();
            _clock.Start();
        };
        Closed += (_, _) => _clock.Stop();
    }
}
