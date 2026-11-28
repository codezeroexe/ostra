using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Ostra.ViewModels;

namespace Ostra.Desktop;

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
            FocusPin();
        };
        DataContextChanged += (_, _) => Wire();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        Closed += (_, _) => _clock.Stop();
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void Wire()
    {
        if (Vm is not MainViewModel vm)
        {
            return;
        }

        vm.ToggleTheme = ToggleTheme;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsLocked))
            {
                FocusPin();
            }
        };
        vm.Palette.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CommandPaletteViewModel.IsOpen) && vm.Palette.IsOpen)
            {
                Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("PaletteBox")?.Focus(), DispatcherPriority.Background);
            }
        };
    }

    private void FocusPin()
    {
        if (Vm?.IsLocked == true)
        {
            Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("PinBox")?.Focus(), DispatcherPriority.Background);
        }
    }

    private void ToggleTheme()
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = app.ActualThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark;
        }
    }

    /// <summary>Ctrl+K palette, Ctrl+N new voucher, Esc closes the palette or the voucher dialog. Palette: arrows and Enter.</summary>
    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (Vm is not MainViewModel vm || e.Handled || vm.IsLocked)
        {
            return;
        }

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (e.RoutedEvent == KeyDownEvent && e.Route == RoutingStrategies.Tunnel)
        {
            if (ctrl && e.Key == Key.K)
            {
                vm.Palette.Open();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.B)
            {
                vm.ToggleSidebarCommand.Execute(null);
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.N)
            {
                vm.Palette.Close();
                vm.NewVoucherCommand.Execute(null);
                e.Handled = true;
            }
            else if (vm.Palette.IsOpen)
            {
                switch (e.Key)
                {
                    case Key.Down: vm.Palette.Move(1); e.Handled = true; break;
                    case Key.Up: vm.Palette.Move(-1); e.Handled = true; break;
                    case Key.Enter: vm.Palette.RunSelected(); e.Handled = true; break;
                    case Key.Escape: vm.Palette.Close(); e.Handled = true; break;
                }
            }

            return;
        }

        // Bubbled: the voucher form gets Esc first (it cancels its own confirmation), then it closes the dialog.
        if (e.Key == Key.Escape && vm.IsEntryOpen)
        {
            vm.CloseEntryCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OpenPalette(object? sender, RoutedEventArgs e) => Vm?.Palette.Open();

    private void DimPressed(object? sender, PointerPressedEventArgs e) => Vm?.CloseEntryCommand.Execute(null);

    private void PaletteDimPressed(object? sender, PointerPressedEventArgs e) => Vm?.Palette.Close();
}
