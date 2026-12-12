using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

public partial class AccountsView : UserControl
{
    private static readonly FilePickerFileType Workbook = new("Excel workbook") { Patterns = new[] { "*.xlsx" } };

    public AccountsView() => InitializeComponent();

    private async void SaveGlTemplate(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AccountsViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the GL template",
            SuggestedFileName = "ostra-gl-accounts.xlsx",
            DefaultExtension = "xlsx",
            FileTypeChoices = new[] { Workbook },
        });
        if (file?.TryGetLocalPath() is string path)
        {
            vm.SaveGlTemplate(path);
        }
    }

    private async void ChooseGlFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AccountsViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a filled-in GL template",
            AllowMultiple = false,
            FileTypeFilter = new[] { Workbook },
        });
        if (System.Linq.Enumerable.FirstOrDefault(files)?.TryGetLocalPath() is string path)
        {
            vm.LoadGlFile(path);
        }
    }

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
