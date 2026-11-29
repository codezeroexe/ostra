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

    private bool _onlyBad;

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
        Run(new BusyState($"Reading {Path.GetFileName(path)}", "This takes a few seconds.", "Importing…"), () =>
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                _file = copy.ToArray();
                FileName = Path.GetFileName(path);
                _onlyBad = false;
                Read();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Clear();
                Fail(new Problem("This file could not be read", "Save it as .xlsx and close it in Excel, then choose it again.", "Choose a file"), ex.Message);
            }
        });
    }

    private void ShowBadRows()
    {
        if (Preview is not { Errors: > 0 } preview)
        {
            Problem = null;
            return;
        }

        int ready = preview.Entries.Sum(e => e.RowHashes.Count);
        string rest = ready == 0
            ? "No rows can be imported until these are fixed."
            : ready == 1 ? "The other row can be imported now." : $"The other {ready} rows can be imported now.";
        Problem = new Problem(
            preview.Errors == 1 ? "1 row needs fixing" : $"{preview.Errors} rows need fixing",
            rest + " Bad rows are marked below.",
            _onlyBad ? "Show all rows" : "Show only bad rows",
            () =>
            {
                _onlyBad = !_onlyBad;
                FillRows();
                ShowBadRows();
            });
    }

    private void FillRows()
    {
        Rows.Clear();
        foreach (ImportRow row in Preview?.Rows.Where(r => !_onlyBad || r.IsError) ?? Enumerable.Empty<ImportRow>())
        {
            Rows.Add(row);
        }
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
            ShowBadRows();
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
        _onlyBad &= Preview.Errors > 0;
        FillRows();
        ShowBadRows();
    }

    private void Clear()
    {
        _file = null;
        Preview = null;
        Rows.Clear();
        _onlyBad = false;
        FileName = "No file chosen";
    }
}
