using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Varavu.Core;
using Varavu.Core.Domain;
using Varavu.Core.Services;

namespace Varavu.ViewModels;

public sealed record AccountRow(long Id, string Code, string Name, string Group, string NormalSide, bool IsActive, bool IsSystem)
{
    public string State => IsSystem ? "System" : IsActive ? "Active" : "Deactivated";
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
    private string _confirmDeleteText = string.Empty;

    public bool IsConfirmingDelete => ConfirmDeleteText.Length > 0;

    partial void OnConfirmDeleteTextChanged(string value) => OnPropertyChanged(nameof(IsConfirmingDelete));

    public override void Refresh()
    {
        long? keep = Selected?.Id;
        var groups = _books.Accounts.ListGroups();
        var groupNames = groups.ToDictionary(g => g.Id, g => g.Name);

        Groups.Clear();
        foreach (AccountGroup g in groups)
        {
            Groups.Add(new Option<long>(g.Id, $"{g.Name} ({g.Nature.ToDb()})"));
        }

        Rows.Clear();
        foreach (Account a in _books.Accounts.ListAccounts())
        {
            Rows.Add(new AccountRow(a.Id, a.Code, a.Name, groupNames[a.GroupId], a.NormalSide.ToDb(), a.IsActive, a.IsSystem));
        }

        Selected = Rows.FirstOrDefault(r => r.Id == keep);
    }

    partial void OnSelectedChanged(AccountRow? value)
    {
        ConfirmDeleteText = string.Empty;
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
        Side = null;
        ConfirmDeleteText = string.Empty;
    }

    [RelayCommand]
    private void Add()
    {
        if (Group is null)
        {
            Fail("Choose a group for the account.");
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
            Fail("Choose a group and a normal side.");
            return;
        }

        long id = Selected.Id;
        if (Try(() => _books.Accounts.UpdateAccount(id, Code, Name, Group.Value, Side.Value)))
        {
            Refresh();
            Ok("Saved. Past vouchers now show the new name.");
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ToggleActive()
    {
        if (Selected is null)
        {
            return;
        }

        bool activate = !Selected.IsActive;
        string name = Selected.Name;
        if (Try(() => _books.Accounts.SetActive(Selected.Id, activate)))
        {
            Refresh();
            Ok(activate ? $"{name} is active again." : $"{name} is deactivated. Its history stays in reports.");
        }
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
}
