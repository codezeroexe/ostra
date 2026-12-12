using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

public sealed record AccountRow(long Id, string Code, string Name, string Group, string NormalSide, bool IsActive, bool IsSystem, string Nature = "")
{
    public string ActiveActionText => IsActive ? "Deactivate" : "Activate";

    public bool CanDelete => !IsSystem;

    public string State => IsSystem ? "System" : IsActive ? "Active" : "Inactive";

    /// <summary>An ordinary account in use (shown with a green chip).</summary>
    public string SideText => NormalSide == "Dr" ? "Debit" : NormalSide == "Cr" ? "Credit" : NormalSide;

    public bool IsPlainActive => IsActive && !IsSystem;

    public bool IsInactive => !IsActive && !IsSystem;

    public bool IsDebit => NormalSide == "Dr";

    public bool IsCredit => NormalSide == "Cr";
}

/// <summary>Chart of Accounts (§4): list, add, rename/regroup, deactivate, delete unused.</summary>
public sealed partial class AccountsViewModel : PageViewModel
{
    private readonly Books _books;

    public AccountsViewModel(Books books)
        : base("Accounts")
    {
        _books = books;
    }

    public ObservableCollection<AccountRow> Rows { get; } = new();

    public ObservableCollection<Option<long>> Groups { get; } = new();

    public IReadOnlyList<Option<Side>> Sides => Options.Sides;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(ToggleActiveCommand), nameof(AskDeleteCommand))]
    private AccountRow? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen))]
    private bool _isAdding;

    public bool IsPanelOpen => IsAdding || Selected is not null;

    // The form. Empty Selected means "new account".
    [ObservableProperty]
    private string _code = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private Option<long>? _group;

    [ObservableProperty]
    private Option<Side>? _side;

    /// <summary>Set while a delete is waiting for confirmation (§6.3).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirmingDelete))]
    private string _confirmDeleteText = string.Empty;

    /// <summary>Set while deactivating an account that still has a balance is waiting for confirmation.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirmingDeactivate))]
    private string _confirmDeactivateText = string.Empty;

    /// <summary>A soft warning about the code (outside its group's range, say). Never blocks saving.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCodeWarning))]
    private string _codeWarning = string.Empty;

    public bool IsConfirmingDelete => ConfirmDeleteText.Length > 0;

    public bool IsConfirmingDeactivate => ConfirmDeactivateText.Length > 0;

    public bool HasCodeWarning => CodeWarning.Length > 0;

    public string DeactivateTitle => $"Deactivate {Selected?.Name}?";

    public string DeleteTitle => $"Delete {Selected?.Name}?";

    public bool IsEditing => Selected is not null;

    public bool IsNewAccount => Selected is null;

    public string PanelTitle => Selected is null ? "Add account" : $"Edit {Selected.Name}";

    public string ToggleActiveText => Selected is { IsActive: false } ? "Activate" : "Deactivate";

    partial void OnCodeChanged(string value) => UpdateCodeWarning();

    partial void OnGroupChanged(Option<long>? value)
    {
        if (value is null)
        {
            return;
        }

        // A new account (or an unchanged group) follows the group: its usual side and the next free code.
        AccountGroup g = _books.Accounts.GetGroup(value.Value);
        if (Selected is null || Selected.Group != g.Name)
        {
            Side = Sides.First(s => s.Value == g.Nature.NormalSide());
        }

        if (Selected is null && string.IsNullOrWhiteSpace(Code))
        {
            Code = _books.Accounts.NextFreeCode(g.Id);
        }

        UpdateCodeWarning();
    }

    private void UpdateCodeWarning()
    {
        CodeWarning = string.Empty;
        if (Group is null || string.IsNullOrWhiteSpace(Code))
        {
            return;
        }

        GroupNature nature = _books.Accounts.GetGroup(Group.Value).Nature;
        if (!ChartOfAccounts.CodeFitsNature(Code.Trim(), nature))
        {
            string range = (ChartOfAccounts.NatureRangeStart(nature) / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);
            CodeWarning = $"Codes for {nature.ToDb()} accounts usually start with {range} (for example {_books.Accounts.NextFreeCode(Group.Value)}). You can keep this code.";
        }
    }

    public override void Refresh()
    {
        long? keep = Selected?.Id;
        var groups = _books.Accounts.ListGroups();
        var groupNames = groups.ToDictionary(g => g.Id, g => g.Name);
        var groupNature = groups.ToDictionary(g => g.Id, g => g.Nature.ToDb());

        Groups.Clear();
        var dupes = groups.GroupBy(g => g.Name).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet();
        foreach (AccountGroup g in groups)
        {
            Groups.Add(new Option<long>(g.Id, dupes.Contains(g.Name) ? $"{g.Name} ({g.Nature.ToDb()})" : g.Name));
        }

        Rows.Clear();
        foreach (Account a in _books.Accounts.ListAccounts())
        {
            Rows.Add(new AccountRow(a.Id, a.Code, a.Name, groupNames[a.GroupId], a.NormalSide.ToDb(), a.IsActive, a.IsSystem, groupNature[a.GroupId]));
        }

        Selected = Rows.FirstOrDefault(r => r.Id == keep);
        OnPropertyChanged(nameof(IsBlank));
    }

    partial void OnSelectedChanged(AccountRow? value)
    {
        ConfirmDeleteText = string.Empty;
        ConfirmDeactivateText = string.Empty;
        OnPropertyChanged(nameof(ToggleActiveText));
        OnPropertyChanged(nameof(DeactivateTitle));
        OnPropertyChanged(nameof(DeleteTitle));
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(IsNewAccount));
        OnPropertyChanged(nameof(PanelTitle));
        OnPropertyChanged(nameof(IsPanelOpen));
        if (value is not null)
        {
            IsAdding = false;
        }

        if (value is null)
        {
            return;
        }

        Account a = _books.Accounts.GetAccount(value.Id);
        Code = a.Code;
        Name = a.Name;
        Group = Groups.FirstOrDefault(g => g.Value == a.GroupId);
        Side = Sides.First(s => s.Value == a.NormalSide);
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        Code = string.Empty;
        Name = string.Empty;
        ConfirmDeleteText = string.Empty;
        ConfirmDeactivateText = string.Empty;
        if (Group is not null)
        {
            // Re-apply the group: its usual side and the next free code.
            Option<long> g = Group;
            Group = null;
            Group = g;
        }
    }

    [RelayCommand]
    private void OpenAdd()
    {
        Ok(string.Empty);
        New();
        IsAdding = true;
    }

    [RelayCommand]
    private void ClosePanel()
    {
        IsAdding = false;
        Selected = null;
    }

    [RelayCommand]
    private void Add()
    {
        if (Group is null)
        {
            Fail("Choose a category for the account.");
            return;
        }

        Account? created = null;
        if (Try(() => created = _books.Accounts.CreateAccount(Code, Name, Group.Value, Side?.Value)))
        {
            Refresh();
            Selected = Rows.First(r => r.Id == created!.Id);
            Ok($"Added {created!.Code} {created.Name}.");
        }
    }

    private bool HasSelection() => Selected is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Save()
    {
        if (Selected is null || Group is null || Side is null)
        {
            Fail("Choose a category.");
            return;
        }

        long id = Selected.Id;
        if (Try(() => _books.Accounts.UpdateAccount(id, Code, Name, Group.Value, Side.Value)))
        {
            Refresh();
            Ok("Saved. Past entries now show the new name.");
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ToggleActive()
    {
        if (Selected is null)
        {
            return;
        }

        if (Selected.IsActive && CurrentBalance(Selected.Id) is { IsZero: false } balance)
        {
            ConfirmDeactivateText =
                $"{Selected.Name} still has a balance of {balance.Abs().ToDisplayString()}{(balance.IsNegative == (Selected.NormalSide == "Dr") ? " (reversed)" : string.Empty)}. " +
                "Deactivating hides it from pickers but the balance stays in reports. Deactivate anyway?";
            return;
        }

        SetActive(!Selected.IsActive);
    }

    [RelayCommand]
    private void ConfirmDeactivate()
    {
        ConfirmDeactivateText = string.Empty;
        SetActive(false);
    }

    [RelayCommand]
    private void CancelDeactivate() => ConfirmDeactivateText = string.Empty;

    private void SetActive(bool activate)
    {
        if (Selected is null)
        {
            return;
        }

        string name = Selected.Name;
        long id = Selected.Id;
        if (Try(() => _books.Accounts.SetActive(id, activate)))
        {
            Refresh();
            Ok(activate ? $"{name} is active again." : $"{name} is deactivated. Its history stays in reports.");
        }
    }

    private Money CurrentBalance(long accountId)
    {
        FiscalYearRecord? fy = _books.Years.Find(FiscalYear.For(_books.Clock.Today));
        return fy is null ? Money.Zero : _books.Ledger.Balance(accountId, fy.Id).Net;
    }

    /// <summary>First step of delete: warns, with the usage count if the account has history (§4.2).</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void AskDelete()
    {
        if (Selected is null)
        {
            return;
        }

        int used = _books.Accounts.UsageCount(Selected.Id);
        if (used > 0)
        {
            Fail($"{Selected.Name} is used in {used} entry line(s) or opening balance. It cannot be deleted; deactivate it instead.");
            return;
        }

        ConfirmDeleteText = $"Delete {Selected.Code} {Selected.Name}? It has no transactions.";
    }

    [RelayCommand]
    private void ConfirmDelete()
    {
        if (Selected is null)
        {
            return;
        }

        string name = Selected.Name;
        long id = Selected.Id;
        ConfirmDeleteText = string.Empty;
        if (Try(() => _books.Accounts.DeleteAccount(id)))
        {
            New();
            Refresh();
            Ok($"Deleted {name}.");
        }
    }

    [RelayCommand]
    private void CancelDelete() => ConfirmDeleteText = string.Empty;

    // ---- GL template: many accounts at once ----------------------------------

    private AccountImportPreview? _glPreview;

    /// <summary>What the chosen GL sheet would add, shown before anything is saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirmingGlImport))]
    private string _glImportText = string.Empty;

    [ObservableProperty]
    private string _glImportTitle = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmGlImportCommand))]
    private int _glReady;

    public bool IsConfirmingGlImport => GlImportText.Length > 0;

    public string GlImportButtonText => GlReady == 1 ? "Add 1 account" : $"Add {GlReady} accounts";

    partial void OnGlReadyChanged(int value) => OnPropertyChanged(nameof(GlImportButtonText));

    /// <summary>Saves the GL template: common accounts not in the books yet, ready to trim and read back.</summary>
    public void SaveGlTemplate(string path)
    {
        if (Try(() => _books.AccountImport.WriteTemplate(path)))
        {
            Ok($"GL template saved to {path}. Delete the rows you do not want, add your own, then choose Add from file.");
        }
    }

    /// <summary>Reads a GL sheet and says what it would add. Nothing is saved until the user confirms.</summary>
    public void LoadGlFile(string path)
    {
        Status = string.Empty;
        CancelGlImport();
        AccountImportPreview? preview = null;
        bool read = Try(() =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            preview = _books.AccountImport.Preview(stream);
        });
        if (!read || preview is null)
        {
            return;
        }

        _glPreview = preview;
        GlReady = preview.Ready;
        GlImportTitle = preview.Ready switch
        {
            0 => "Nothing new to add from this sheet",
            1 => "Add 1 account from this sheet?",
            _ => $"Add {preview.Ready} accounts from this sheet?",
        };
        GlImportText = DescribeGlPreview(preview);
    }

    /// <summary>Plain words for a GL sheet's preview: counts, new categories, and the first few rows that need fixing.</summary>
    public static string DescribeGlPreview(AccountImportPreview preview)
    {
        var parts = new List<string>();
        var newCats = preview.NewCategories.Select(r => r.Category).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (newCats.Count > 0)
        {
            parts.Add($"New categories: {string.Join(", ", newCats)}.");
        }

        if (preview.Skipped > 0)
        {
            parts.Add(preview.Skipped == 1 ? "1 row is already in your books and is skipped." : $"{preview.Skipped} rows are already in your books and are skipped.");
        }

        if (preview.Errors > 0)
        {
            var bad = preview.Rows.Where(r => !r.IsReady && !r.IsSkipped).ToList();
            parts.Add(bad.Count == 1 ? "1 row needs fixing and is left out:" : $"{bad.Count} rows need fixing and are left out:");
            parts.AddRange(bad.Take(5).Select(r => $"Row {r.Row}: {r.Result}"));
            if (bad.Count > 5)
            {
                parts.Add($"and {bad.Count - 5} more.");
            }
        }

        if (preview.Ready > 0 && parts.Count == 0)
        {
            parts.Add("Every row is ready.");
        }

        return string.Join(Environment.NewLine, parts);
    }

    private bool CanConfirmGlImport() => GlReady > 0;

    [RelayCommand(CanExecute = nameof(CanConfirmGlImport))]
    private void ConfirmGlImport()
    {
        if (_glPreview is null)
        {
            return;
        }

        AccountImportPreview preview = _glPreview;
        int added = 0;
        CancelGlImport();
        if (Try(() => added = _books.AccountImport.Post(preview)))
        {
            Refresh();
            Ok(added == 1 ? "Added 1 account." : $"Added {added} accounts.");
        }
    }

    [RelayCommand]
    private void CancelGlImport()
    {
        _glPreview = null;
        GlReady = 0;
        GlImportTitle = string.Empty;
        GlImportText = string.Empty;
    }
}
