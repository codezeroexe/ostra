using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;

namespace Ostra.ViewModels;

/// <summary>One account shown under its category in the tree.</summary>
public sealed record AccountLine(string Code, string Name, bool IsActive, bool IsLast);

public sealed record GroupRow(long Id, string Name, string Display, string Nature, int Accounts, IReadOnlyList<AccountLine>? Items = null)
{
    public IReadOnlyList<AccountLine> Lines => Items ?? Array.Empty<AccountLine>();

    public string AccountsText => Accounts switch { 0 => "No accounts", 1 => "1 account", _ => $"{Accounts} accounts" };
}

/// <summary>One line of the category tree: a top-level category, a sub-category or an account, with the connector lines to draw.</summary>
public sealed record TreeNode(
    int Depth, string Title, string Code, string CountText, bool IsActive, bool IsLast, IReadOnlyList<bool> Guides, string Nature, GroupRow? Group)
{
    public bool IsRoot => Depth == 0;

    public bool IsAccount => Group is null;

    public bool IsGroup => Group is not null;

    public bool HasElbow => Depth > 0;

    public bool HasCount => CountText.Length > 0;

    public bool HasCode => Code.Length > 0;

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

    /// <summary>The whole chart as one tree: categories, sub-categories and their accounts, in drawing order.</summary>
    public IReadOnlyList<TreeNode> Tree { get; private set; } = Array.Empty<TreeNode>();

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
    private bool _isPanelOpen;

    public string PanelTitle => Selected is null ? "Add category" : $"Rename {Selected.Name}";

    [RelayCommand]
    private void OpenAdd()
    {
        Selected = null;
        Name = string.Empty;
        IsPanelOpen = true;
        OnPropertyChanged(nameof(PanelTitle));
    }

    [RelayCommand]
    private void ClosePanel()
    {
        IsPanelOpen = false;
        Selected = null;
        Name = string.Empty;
    }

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

        var tree = new List<TreeNode>();
        string[] natureOrder = { "asset", "liability", "equity", "income", "expense" };
        void Emit(AccountGroup g, int depth, IReadOnlyList<bool> guides, bool isLast)
        {
            GroupRow row = Rows.First(r => r.Id == g.Id);
            tree.Add(new TreeNode(depth, g.Name, string.Empty, row.Accounts > 0 ? row.AccountsText : string.Empty, true, isLast, guides, row.Nature, row));
            var kids = children[g.Id].OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToList();
            var lines = row.Lines;
            int total = kids.Count + lines.Count;
            List<bool> next = new(guides);
            if (depth >= 1)
            {
                next.Add(!isLast);
            }

            for (int i = 0; i < kids.Count; i++)
            {
                Emit(kids[i], depth + 1, next, i == total - 1);
            }

            for (int i = 0; i < lines.Count; i++)
            {
                AccountLine a = lines[i];
                tree.Add(new TreeNode(depth + 1, a.Name, a.Code, string.Empty, a.IsActive, kids.Count + i == total - 1, next, row.Nature, null));
            }
        }

        foreach (AccountGroup root in children[null].OrderBy(x => Array.IndexOf(natureOrder, x.Nature.ToDb())).ThenBy(x => x.SortOrder).ThenBy(x => x.Name))
        {
            Emit(root, 0, Array.Empty<bool>(), true);
        }

        Tree = tree;
        OnPropertyChanged(nameof(Tree));
        Parent = Parents[0];
        Nature ??= Natures[0];
        Selected = Rows.FirstOrDefault(r => r.Id == keep);
    }

    partial void OnSelectedChanged(GroupRow? value)
    {
        OnPropertyChanged(nameof(ShowsNoAccounts));
        if (value is not null)
        {
            Name = value.Name;
            IsPanelOpen = true;
        }

        OnPropertyChanged(nameof(PanelTitle));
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
            IsPanelOpen = false;
            Refresh();
            Ok($"Added the category {created!.Name}. Choose it when you add an account.");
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
            ClosePanel();
            Refresh();
            Ok("Renamed. Accounts in the category keep their history.");
        }
    }
}
