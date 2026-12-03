using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

public partial class OpeningBalancesView : UserControl
{
    public OpeningBalancesView() => InitializeComponent();

    // The first selection (nothing removed) is the screen loading, not a new year.
    private void YearPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (e.RemovedItems.Count > 0 && e.AddedItems.Count > 0 && DataContext is OpeningBalancesViewModel vm)
        {
            vm.YearLabel = (string)e.AddedItems[0]!;
            vm.LoadYearCommand.Execute(null);
        }
    }

    private void DateLeft(object? sender, RoutedEventArgs e) => (DataContext as OpeningBalancesViewModel)?.ApplyBooksBegin();

    private void DateKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            (DataContext as OpeningBalancesViewModel)?.ApplyBooksBegin();
            e.Handled = true;
        }
    }
}
