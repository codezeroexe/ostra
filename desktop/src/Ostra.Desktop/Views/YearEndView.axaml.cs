using Avalonia.Controls;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

public partial class YearEndView : UserControl
{
    public YearEndView() => InitializeComponent();

    // The first selection (nothing removed) is the screen loading, not a new year.
    private void YearPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (e.RemovedItems.Count > 0 && e.AddedItems.Count > 0 && DataContext is YearEndViewModel vm)
        {
            vm.YearLabel = (string)e.AddedItems[0]!;
            vm.ShowCommand.Execute(null);
        }
    }
}
