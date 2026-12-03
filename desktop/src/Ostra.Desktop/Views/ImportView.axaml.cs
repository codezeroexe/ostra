using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

public partial class ImportView : UserControl
{
    private static readonly FilePickerFileType Workbook = new("Excel workbook") { Patterns = new[] { "*.xlsx" } };

    public ImportView()
    {
        InitializeComponent();
        AddHandler(Controls.ErrorBox.ActionRequestedEvent, (_, e) => ChooseFile(this, e));
        Border zone = this.FindControl<Border>("DropZone")!;
        zone.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            bool ok = Dropped(e) is not null;
            e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
            zone.Classes.Set("over", ok);
        });
        zone.AddHandler(DragDrop.DragLeaveEvent, (_, _) => zone.Classes.Set("over", false));
        zone.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            zone.Classes.Set("over", false);
            if (Dropped(e) is string path)
            {
                (DataContext as ImportViewModel)?.Load(path);
            }
        });
    }

    private static string? Dropped(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath())
            .FirstOrDefault(p => p?.EndsWith(".xlsx", System.StringComparison.OrdinalIgnoreCase) == true);

    private async void ChooseFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a sheet to import",
            AllowMultiple = false,
            FileTypeFilter = new[] { Workbook },
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is string path)
        {
            vm.Load(path);
        }
    }

    private async void DownloadTemplate(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the import template",
            SuggestedFileName = "ostra-import.xlsx",
            DefaultExtension = "xlsx",
            FileTypeChoices = new[] { Workbook },
        });
        if (file?.TryGetLocalPath() is string path)
        {
            vm.SaveTemplate(path);
        }
    }
}
