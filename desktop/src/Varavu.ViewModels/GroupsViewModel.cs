using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Varavu.Core;
using Varavu.Core.Domain;

namespace Varavu.ViewModels;

/// <summary>One account shown under its category in the tree.</summary>
public sealed record AccountLine(string Code, string Name, bool IsActive, bool IsLast);

public sealed record GroupRow(long Id, string Name, string Display, string Nature, int Accounts, IReadOnlyList<AccountLine>? Items = null)
{
    public IReadOnlyList<AccountLine> Lines => Items ?? Array.Empty<AccountLine>();

    public string AccountsText => Accounts switch { 0 => "No accounts", 1 => "1 account", _ => $"{Accounts} accounts" };
}

/// <summary>One bar of the grouped list: a nature (Assets, Liabilities...) and the groups under it.</summary>
public sealed record GroupSection(string Title, string Nature, IReadOnlyList<GroupRow> Rows);

/// <summary>Account groups (§4.1): add your own categories, such as "Bank accounts" under Cash and bank, or "Taxes" under Expenses.</summary>
public sealed partial class GroupsViewModel : PageViewModel
{
    private readonly Books _books;

    public GroupsViewModel(Books books)
        : base("Categories")
    {
        _books = books;
    }

    public ObservableCollection<GroupRow> Rows { get; } = new();

    /// <summary>The same groups arranged under Assets, Liabilities, Capital, Income and Expenses.</summary>
    public IReadOnlyList<GroupSection> Sections { get; private set; } = Array.Empty<GroupSection>();

    /// <summary>Where a new group can go: under any existing group, or as a new top-level group.</summary>
    public ObservableCollection<Option<long?>> Parents { get; } = new();

    public IReadOnlyList<Option<GroupNature>> Natures { get; } = new[]
    {
        new Option<GroupNature>(GroupNature.Asset, "Asset"),
        new Option<GroupNature>(GroupNature.Liability, "Liability"),
        new Option<GroupNature>(GroupNature.Equity, "Capital"),
        new Option<GroupNature>(GroupNature.Income, "Income"),
        new Option<GroupNature>(GroupNature.Expense, "Expense"),
    };

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(IsNewCategory))]
    private GroupRow? _selected;

    public bool IsEditing => Selected is not null;

    public bool IsNewCategory => Selected is null;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NatureIsFixed))]
    private Option<long?>? _parent;

    [ObservableProperty]
    private Option<GroupNature>? _nature;

    /// <summary>A sub-group always takes its parent's nature, so the choice only applies to a top-level group.</summary>
    public bool NatureIsFixed => Parent?.Value is not null;

    public override void Refresh()
    {
        long? keep = Selected?.Id;
        var groups = _books.Accounts.ListGroups();
        var children = groups.ToLookup(g => g.ParentId);
        var byGroup = _books.Accounts.ListAccounts().GroupBy(a => a.GroupId).ToDictionary(
            g => g.Key,
            g =>
            {
                var ordered = g.OrderBy(a => a.Code, StringComparer.Ordinal).ToList();
                return (IReadOnlyList<AccountLine>)ordered.Select((a, i) => new AccountLine(a.Code, a.Name, a.IsActive, i == ordered.Count - 1)).ToList();
            });

        Rows.Clear();
        Parents.Clear();
        Parents.Add(new Option<long?>(null, "(top level)"));
        void Walk(long? parent, int depth)
        {
            foreach (AccountGroup g in children[parent].OrderBy(x => x.SortOrder).ThenBy(x => x.Name))
            {
                string indent = new(' ', depth * 4);
                Rows.Add(new GroupRow(g.Id, g.Name, indent + g.Name, g.Nature.ToDb(), byGroup.GetValueOrDefault(g.Id)?.Count ?? 0, byGroup.GetValueOrDefault(g.Id)));
                Parents.Add(new Option<long?>(g.Id, indent + g.Name));
                Walk(g.Id, depth + 1);
            }
        }

        Walk(null, 0);
        Sections = new[]
        {
            ("asset", "Assets"), ("liability", "Liabilities"), ("equity", "Capital"), ("income", "Income"), ("expense", "Expenses"),
        }.Select(n => new GroupSection(n.Item2, n.Item1, Rows.Where(r => r.Nature == n.Item1).ToList())).Where(x => x.Rows.Count > 0).ToList();
        OnPropertyChanged(nameof(Sections));
        Parent = Parents[0];
        Nature ??= Natures[0];
        Selected = Rows.FirstOrDefault(r => r.Id == keep);
    }

    partial void OnSelectedChanged(GroupRow? value)
    {
        if (value is not null)
        {
            Name = value.Name;
        }
    }

    [RelayCommand]
    private void Add()
    {
        AccountGroup? created = null;
        long? parent = Parent?.Value;
        GroupNature nature = Nature?.Value ?? GroupNature.Asset;
        if (Try(() => created = _books.Accounts.CreateGroup(Name, nature, parent)))
        {
            Name = string.Empty;
            Refresh();
            Ok($"Added the group {created!.Name}. Choose it when you add an account.");
        }
    }

    private bool HasSelection() => Selected is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Rename()
    {
        if (Selected is null)
        {
            return;
        }

        long id = Selected.Id;
        if (Try(() => _books.Accounts.RenameGroup(id, Name)))
        {
            Refresh();
            Ok("Renamed. Accounts in the group keep their history.");
        }
    }
}
