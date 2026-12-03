using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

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

    /// <summary>Beside the side panel there is no room for every column, so Code and State give way (both are in the panel).</summary>
    private void FitColumns(object? sender, SizeChangedEventArgs e)
    {
        if (sender is DataGrid grid)
        {
            grid.Columns[0].IsVisible = grid.Columns[3].IsVisible = e.NewSize.Width >= 600;
        }
    }
}
