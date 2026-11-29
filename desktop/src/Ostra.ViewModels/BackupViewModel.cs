using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;

namespace Ostra.ViewModels;

/// <summary>
/// Backup and restore (requirements §13). A backup is one ordinary file. Restore replaces the ledger with a
/// backup after keeping the current file beside it; the app then has to close and be opened again.
/// </summary>
public sealed partial class BackupViewModel : PageViewModel
{
    private readonly Books _books;
    private readonly string _livePath;
    private readonly Func<DateTime> _now;

    public BackupViewModel(Books books, string livePath, string defaultFolder, Func<DateTime>? now = null)
        : base("Backup and restore")
    {
        _books = books;
        _livePath = livePath;
        _now = now ?? (() => DateTime.Now);
        _backupPath = books.SuggestBackupPath(defaultFolder);
        DefaultFolder = defaultFolder;
    }

    public string DefaultFolder { get; }

    public string LivePath => _livePath;

    [ObservableProperty]
    private string _backupPath;

    [ObservableProperty]
    private string _restorePath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    private string _confirmText = string.Empty;

    /// <summary>True once a restore has replaced the file: nothing else can be done until Ostra is reopened.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUse))]
    private bool _needsRestart;

    private string _confirmKind = string.Empty;

    public bool IsConfirming => ConfirmText.Length > 0;

    public bool CanUse => !NeedsRestart;

    public string ConfirmButtonText => _confirmKind == "restore" ? "Yes, restore" : "Yes, replace it";

    public string ConfirmTitle => _confirmKind == "restore" ? "Restore from this backup?" : "Replace the old backup?";

    public override void Refresh()
    {
        if (!NeedsRestart)
        {
            BackupPath = _books.SuggestBackupPath(Path.GetDirectoryName(BackupPath) is { Length: > 0 } d ? d : DefaultFolder);
        }
    }

    [RelayCommand]
    private void BackUp()
    {
        if (string.IsNullOrWhiteSpace(BackupPath))
        {
            Fail("Choose where to save the backup.");
            return;
        }

        if (File.Exists(BackupPath))
        {
            _confirmKind = "overwrite";
            OnPropertyChanged(nameof(ConfirmButtonText));
            OnPropertyChanged(nameof(ConfirmTitle));
            ConfirmText = $"{BackupPath} already exists. Replace it with a new backup?";
            return;
        }

        Save(overwrite: false);
    }

    private void Save(bool overwrite)
    {
        Run(new BusyState("Saving the backup", "Do not remove the drive.", "Saving…"), () =>
        {
            try
            {
                _books.Backup(BackupPath, overwrite);
                Ok($"Backup saved to {BackupPath}. Keep a copy on a pen drive or in the cloud.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Fail(new Problem("Backup was not saved", "The drive may be full or removed. Your books are unchanged.", "Choose another place"), ex.Message);
            }
        });
    }

    [RelayCommand]
    private void AskRestore()
    {
        if (string.IsNullOrWhiteSpace(RestorePath))
        {
            Fail("Choose the backup file to restore.");
            return;
        }

        if (Books.SamePath(Path.GetFullPath(RestorePath), Path.GetFullPath(_livePath)))
        {
            Fail("That is the file Ostra is using now. Choose a backup.");
            return;
        }

        string? problem = Books.CheckBackup(RestorePath);
        if (problem is not null)
        {
            Fail(WrongFile(problem), problem);
            return;
        }

        _confirmKind = "restore";
        OnPropertyChanged(nameof(ConfirmButtonText));
        OnPropertyChanged(nameof(ConfirmTitle));
        ConfirmText = $"Replace all current books with {RestorePath}? Everything entered since that backup is lost from the app. " +
            "The current books are kept as a file beside them, and Ostra must then be closed and opened again.";
    }

    [RelayCommand]
    private void ConfirmAction()
    {
        string kind = _confirmKind;
        ConfirmText = string.Empty;
        if (kind == "overwrite")
        {
            Save(overwrite: true);
            return;
        }

        if (kind != "restore")
        {
            return;
        }

        string source = RestorePath;
        string? problem = Books.CheckBackup(source);
        if (problem is not null || Books.SamePath(Path.GetFullPath(source), Path.GetFullPath(_livePath)))
        {
            Fail(problem ?? "That is the file Ostra is using now. Choose a backup.");
            return;
        }

        Run(new BusyState("Restoring your books", "Do not close Ostra.", "Restoring…"), () => Replace(source));
    }

    private static Problem WrongFile(string problem) => new(
        problem.Contains("not an Ostra backup", StringComparison.Ordinal) ? "This is not an Ostra backup" : "This backup cannot be used",
        problem.Contains("not an Ostra backup", StringComparison.Ordinal)
            ? "Nothing was replaced. Pick a file saved from Backup and restore."
            : problem + " Nothing was replaced.",
        "Choose another file");

    private void Replace(string source)
    {
        string? safety = null;
        _books.Dispose();
        try
        {
            safety = Books.Restore(source, _livePath, _now());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The books are already closed, so nothing else can run. Say so instead of leaving a broken screen.
            NeedsRestart = true;
            Fail($"The restore did not finish: {ex.Message} Close Ostra and open it again, then check your books.");
            return;
        }

        NeedsRestart = true;
        Ok($"Restored from {source}. Your previous books are saved as {safety ?? "(none)"}. Close Ostra and open it again.");
    }

    [RelayCommand]
    private void CancelConfirm() => ConfirmText = string.Empty;
}
