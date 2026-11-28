using Avalonia.Controls;
using Varavu.ViewModels;

namespace Varavu.Desktop.Views;

public partial class GroupsView : UserControl
{
    public GroupsView() => InitializeComponent();

    /// <summary>Picking a category line selects it for renaming; account lines only describe the tree.</summary>
    private void NodePicked(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: TreeNode { Group: { } row } } && DataContext is GroupsViewModel vm)
        {
            vm.Selected = row;
        }
    }
}
