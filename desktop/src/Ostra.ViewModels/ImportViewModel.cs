using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

/// <summary>Excel import, opened from Entries: choose a sheet, see what each row will do, then post the good ones.</summary>
public sealed partial class ImportViewModel : PageViewModel
{
    private readonly Books _books;
    private readonly Action _back;
    private byte[]? _file;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile), nameof(ReadyText), nameof(ErrorText), nameof(ImportedText), nameof(HasErrors), nameof(HasImported), nameof(PostText))]
    [NotifyCanExecuteChangedFor(nameof(PostCommand))]
    private ImportPreview? _preview;

    [ObservableProperty]
    private string _fileName = "No file chosen";

    public ImportViewModel(Books books, Action back)
        : base("Import from Excel")
    {
        _books = books;
        _back = back;
    }

    public ObservableCollection<ImportRow> Rows { get; } = new();

    public bool HasFile => Preview is not null;

    public string ReadyText => Count(Preview?.Entries.Count ?? 0, "entry", "entries") + " ready";

    public string ErrorText => Count(Preview?.Errors ?? 0, "row", "rows") + " with errors";

    public string ImportedText => $"{Preview?.Imported ?? 0} already imported";

    public bool HasErrors => Preview?.Errors > 0;

    public bool HasImported => Preview?.Imported > 0;

    public string PostText => "Post " + Count(Preview?.Entries.Count ?? 0, "entry", "entries");

    /// <summary>Reads a sheet. It may still be open in Excel, so it is opened for shared reading.</summary>
    public void Load(string path)
    {
        Status = string.Empty;
        if (!Try(() =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            _file = copy.ToArray();
            Read();
        }))
        {
            Clear();
            return;
        }

        FileName = Path.GetFileName(path);
    }

    public void SaveTemplate(string path)
    {
        if (Try(() => _books.Import.WriteTemplate(path)))
        {
            Ok($"Template saved to {path}");
        }
    }

    // The books may have changed since the preview was made.
    public override void Refresh()
    {
        if (_file is not null)
        {
            Try(Read);
        }
    }

    private bool CanPost() => Preview?.Entries.Count > 0;

    [RelayCommand(CanExecute = nameof(CanPost))]
    private void Post()
    {
        ImportPreview preview = Preview!;
        int posted = 0;
        bool ok = Try(() => posted = _books.Import.Post(preview));
        Try(Read);
        if (ok)
        {
            Ok($"Posted {Count(posted, "entry", "entries")}.");
        }
    }

    [RelayCommand]
    private void Back()
    {
        Clear();
        Status = string.Empty;
        _back();
    }

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    private void Read()
    {
        using var stream = new MemoryStream(_file!);
        Preview = _books.Import.Preview(stream);
        Rows.Clear();
        foreach (ImportRow row in Preview.Rows)
        {
            Rows.Add(row);
        }
    }

    private void Clear()
    {
        _file = null;
        Preview = null;
        Rows.Clear();
        FileName = "No file chosen";
    }
}
