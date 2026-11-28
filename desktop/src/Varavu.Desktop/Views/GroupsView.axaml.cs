using Avalonia.Controls;
using Avalonia.VisualTree;
using Varavu.ViewModels;

namespace Varavu.Desktop.Views;

public partial class GroupsView : UserControl
{
    private bool _clearing;

    public GroupsView() => InitializeComponent();

    /// <summary>The list is one ListBox per bar; picking a row in one clears the others so a single row is selected.</summary>
    private void GroupPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_clearing || sender is not ListBox picked || picked.SelectedItem is not GroupRow row || DataContext is not GroupsViewModel vm)
        {
            return;
        }

        _clearing = true;
        foreach (ListBox other in this.GetVisualDescendants().OfType<ListBox>().Where(l => !ReferenceEquals(l, picked)))
        {
            other.SelectedItem = null;
        }

        _clearing = false;
        vm.Selected = row;
    }
}
