using Avalonia.Controls;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

public partial class GroupsView : UserControl
{
    public GroupsView() => InitializeComponent();

    private void ClearPick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => TreeList.SelectedItem = null;

    /// <summary>Picking a category line selects it for renaming; account lines only describe the tree.</summary>
    private void NodePicked(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: TreeNode { Group: { } row } } && DataContext is GroupsViewModel vm)
        {
            vm.Selected = row;
        }
    }
}
