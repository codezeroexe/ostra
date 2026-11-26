using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Varavu.ViewModels;

namespace Varavu.Desktop.Views;

public partial class BackupView : UserControl
{
    private static readonly FilePickerFileType Ledger = new("Varavu books") { Patterns = new[] { "*.db" } };

    public BackupView() => InitializeComponent();

    private async void ChooseBackup(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not BackupViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save backup as",
            SuggestedFileName = Path.GetFileName(vm.BackupPath),
            DefaultExtension = "db",
            FileTypeChoices = new[] { Ledger },
            ShowOverwritePrompt = false,
        });
        if (file?.TryGetLocalPath() is string path)
        {
            vm.BackupPath = path;
        }
    }

    private async void ChooseRestore(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not BackupViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a backup to restore",
            AllowMultiple = false,
            FileTypeFilter = new[] { Ledger },
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is string path)
        {
            vm.RestorePath = path;
        }
    }

    private void CloseApp(object? sender, RoutedEventArgs e) => (TopLevel.GetTopLevel(this) as Window)?.Close();
}
