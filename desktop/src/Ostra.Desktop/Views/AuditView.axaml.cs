using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

public partial class AuditView : UserControl
{
    public AuditView() => InitializeComponent();

    private void ExportExcel(object? sender, RoutedEventArgs e) => Save(".xlsx", "Excel workbook", "*.xlsx");

    private void ExportPdf(object? sender, RoutedEventArgs e) => Save(".pdf", "PDF", "*.pdf");

    private async void Save(string extension, string kind, string pattern)
    {
        if (DataContext is not AuditViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not IStorageProvider storage)
        {
            return;
        }

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export audit trail",
            SuggestedFileName = vm.SuggestFileName(extension),
            DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = new[] { new FilePickerFileType(kind) { Patterns = new[] { pattern } } },
        });
        if (file?.TryGetLocalPath() is string path)
        {
            if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                path += extension;
            }

            vm.ExportCommand.Execute(path);
        }
    }
}
