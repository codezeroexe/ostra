using Avalonia.Controls.Primitives;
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

    // Menus open in their own popup, so the window behind them is dimmed from here, for every menu at once.
    static MainWindow() => FlyoutBase.IsOpenProperty.Changed.AddClassHandler<MenuFlyout>((menu, e) =>
    {
        if (menu.Target is { } target && TopLevel.GetTopLevel(target) is MainWindow window)
        {
            window.FindControl<Border>("MenuDim")!.IsVisible = e.GetNewValue<bool>();
        }
    });

    public MainWindow()
    {
        InitializeComponent();
        FitWindowButtons(sidebarOpen: true);

        _clock.Tick += (_, _) =>
        {
            Vm?.Tick();
            Vm?.LockIfIdle();
        };
        AddHandler(KeyDownEvent, (_, _) => Vm?.Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, (_, _) => Vm?.Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => Vm?.Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        Opened += (_, _) =>
        {
            PlaceHintSoon();
            (DataContext as MainViewModel)?.SelectedPage.Refresh();
            _clock.Start();
            FocusPin();
        };
        DataContextChanged += (_, _) =>
        {
            Wire();
            Vm?.Touch();
        };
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

        ApplyTheme(vm.IsDark);
        SizeChanged += (_, _) => PlaceHintSoon();
        PlaceHintSoon();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsDark))
            {
                ApplyTheme(vm.IsDark);
            }
            else if (e.PropertyName == nameof(MainViewModel.HintIndex))
            {
                PlaceHintSoon();
            }

            if (e.PropertyName == nameof(MainViewModel.IsSidebarOpen))
            {
                FitWindowButtons(vm.IsSidebarOpen);
            }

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

    // A Mac's window buttons sit top left, over the sidebar; Windows puts them top right, over the content.
    private void FitWindowButtons(bool sidebarOpen)
    {
        bool mac = OperatingSystem.IsMacOS();
        this.FindControl<DockPanel>("Sidebar")!.Margin = new Thickness(10, mac ? 32 : 8, 6, 0);
        this.FindControl<Border>("ContentCard")!.Margin = new Thickness(sidebarOpen ? 0 : 8, mac && sidebarOpen ? 8 : 32, 8, 0);
    }

    private void FocusPin()
    {
        if (Vm?.IsLocked == true)
        {
            Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("PinBox")?.Focus(), DispatcherPriority.Background);
        }
    }

    private static void ApplyTheme(bool dark)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        }
    }

    // After layout, so a page change or a resize has already moved the control.
    private void PlaceHintSoon() => Dispatcher.UIThread.Post(PlaceHint, DispatcherPriority.Background);

    private void PlaceHint()
    {
        if (Vm is not { CurrentHint: { } hint } vm || this.FindControl<Canvas>("HintLayer") is not { } layer
            || this.FindControl<Border>("HintSpot") is not { } spot || this.FindControl<Border>("HintCard") is not { } card)
        {
            return;
        }

        ListBox nav = this.FindControl<ListBox>("NavList")!;
        Control? target = hint.Target switch
        {
            "new" => this.FindControl<Button>("NewButton") is { IsEffectivelyVisible: true } add ? add : nav.ContainerFromItem(vm.VoucherList),
            "theme" => this.FindControl<Button>("ThemeButton"),
            "settings" => this.FindControl<Button>("GearButton"),
            "entries" => nav.ContainerFromItem(vm.VoucherList),
            "phone" => nav.ContainerFromItem(vm.PhoneInbox),
            "reports" => nav.ContainerFromItem(vm.Reports),
            "bills" => nav.ContainerFromItem(vm.Planner),
            _ => nav.ContainerFromItem(vm.Budgets),
        };
        if (target?.TranslatePoint(default, layer) is not Point at)
        {
            return;
        }

        spot.Width = target.Bounds.Width + 6;
        spot.Height = target.Bounds.Height + 6;
        Canvas.SetLeft(spot, at.X - 3);
        Canvas.SetTop(spot, at.Y - 3);
        card.Measure(Size.Infinity);
        // Beside the control, or under it when there is no room to the right.
        bool beside = at.X + target.Bounds.Width + 16 + card.Width <= layer.Bounds.Width;
        double top = beside ? at.Y - 8 : at.Y + target.Bounds.Height + 12;
        Canvas.SetLeft(card, beside ? at.X + target.Bounds.Width + 16 : Math.Max(8, at.X + target.Bounds.Width - card.Width));
        Canvas.SetTop(card, Math.Max(8, Math.Min(top, layer.Bounds.Height - card.DesiredSize.Height - 12)));
        this.FindControl<Button>("HintNext")?.Focus();
    }

    /// <summary>Ctrl+K palette, Ctrl+N new voucher, Esc closes the palette or the voucher dialog. Palette: arrows and Enter.</summary>
    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (Vm is not MainViewModel vm || e.Handled || vm.IsLocked)
        {
            return;
        }

        // The tour holds the keyboard: Esc ends it, everything else stays on its buttons.
        if (vm.IsHinting)
        {
            if (e.Key == Key.Escape)
            {
                vm.EndHintsCommand.Execute(null);
                e.Handled = true;
            }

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
