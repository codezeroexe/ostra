using Ostra.ViewModels;
using Avalonia.Interactivity;
using Avalonia;
using System;
using Avalonia.Controls;

namespace Ostra.Desktop.Views;

public partial class PlannerView : UserControl
{
    public PlannerView()
    {
        InitializeComponent();
    }

    private void Run(object? sender, Func<PlannerViewModel, System.Windows.Input.ICommand> command)
    {
        if (DataContext is PlannerViewModel vm && (sender as StyledElement)?.DataContext is PlannerRow row)
        {
            command(vm).Execute(row);
        }
    }

    // From the menu, an entry opens the same dialog so the amount, date and account can be checked.
    private void OnMakeEntry(object? sender, RoutedEventArgs e) => Run(sender, vm => vm.OpenPayCommand);

    private void OnEdit(object? sender, RoutedEventArgs e) => Run(sender, vm => vm.EditCommand);

    private void OnUndo(object? sender, RoutedEventArgs e) => Run(sender, vm => vm.UndoCommand);

    private void OnDelete(object? sender, RoutedEventArgs e) => Run(sender, vm => vm.AskDeleteCommand);
}
