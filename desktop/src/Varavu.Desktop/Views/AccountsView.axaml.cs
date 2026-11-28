using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Varavu.ViewModels;

namespace Varavu.Desktop.Views;

public partial class AccountsView : UserControl
{
    public AccountsView() => InitializeComponent();

    private void OnToggleActive(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AccountsViewModel vm && (sender as StyledElement)?.DataContext is AccountRow row)
        {
            vm.Selected = row;
            vm.ToggleActiveCommand.Execute(null);
        }
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AccountsViewModel vm && (sender as StyledElement)?.DataContext is AccountRow row)
        {
            vm.Selected = row;
            vm.AskDeleteCommand.Execute(null);
        }
    }
}
