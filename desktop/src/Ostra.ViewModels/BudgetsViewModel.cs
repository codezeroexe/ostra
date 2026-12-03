using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

/// <summary>Something a budget can be set on: an income or expense category, or a single account in one.</summary>
public sealed record BudgetTarget(long? AccountId, long? GroupId, string Label)
{
    public override string ToString() => Label;
}

public sealed record BudgetRow(string Name, string Kind, string Budget, string Actual, string Available, int Percent, BudgetState State, long? AccountId, long? GroupId)
{
    public string PercentText => Percent + "%";

    public string StateText => State switch
    {
        BudgetState.Over => "Over budget",
        BudgetState.Near => "Near the limit",
        _ => "On track",
    };

    public double Bar => Math.Min(100, Percent);
}

/// <summary>Monthly or yearly budgets per category or account, with what has been spent against them.</summary>
public sealed partial class BudgetsViewModel : PageViewModel
{
    private readonly Books _books;

    public BudgetsViewModel(Books books)
        : base("Budgets")
    {
        _books = books;
        Months = new[] { new Option<int?>(null, "Whole year") }
            .Concat(new[] { 4, 5, 6, 7, 8, 9, 10, 11, 12, 1, 2, 3 }.Select(m => new Option<int?>(m, CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(m))))
            .ToArray();
        _month = Months[0];
        _formMonth = Months[0];
        Refresh();
    }

    public IReadOnlyList<Option<int?>> Months { get; }

    public ObservableCollection<FiscalYear> Years { get; } = new();

    public ObservableCollection<BudgetTarget> Targets { get; } = new();

    public ObservableCollection<BudgetRow> Rows { get; } = new();

    [ObservableProperty]
    private FiscalYear? _year;

    [ObservableProperty]
    private Option<int?> _month;

    [ObservableProperty]
    private bool _isPanelOpen;

    [RelayCommand]
    private void OpenAdd()
    {
        FormMonth = Month;
        FormAmount = string.Empty;
        IsPanelOpen = true;
    }

    [RelayCommand]
    private void ClosePanel() => IsPanelOpen = false;

    [ObservableProperty]
    private BudgetTarget? _formTarget;

    [ObservableProperty]
    private Option<int?> _formMonth;

    [ObservableProperty]
    private string _formAmount = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    public bool HasRows => Rows.Count > 0;

    public override void Refresh()
    {
        FiscalYear current = FiscalYear.For(_books.Clock.Today);
        FiscalYear? keep = Year;
        Years.Clear();
        foreach (FiscalYear fy in _books.Years.List().Select(r => r.Year).Append(current).Append(new FiscalYear(current.StartYear + 1)).Append(keep ?? current).Distinct().OrderByDescending(f => f.StartYear))
        {
            Years.Add(fy);
        }

        Year = keep is FiscalYear k && Years.Contains(k) ? k : current;

        BudgetTarget? keepTarget = FormTarget;
        Targets.Clear();
        var groups = _books.Accounts.ListGroups().Where(g => g.Nature is GroupNature.Expense or GroupNature.Income).ToDictionary(g => g.Id);
        foreach (AccountGroup g in groups.Values.OrderBy(g => g.Nature).ThenBy(g => g.SortOrder).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
        {
            Targets.Add(new BudgetTarget(null, g.Id, g.Name + " (category)"));
        }

        foreach (Account a in _books.Accounts.ListAccounts(includeInactive: false).Where(a => groups.ContainsKey(a.GroupId)).OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            Targets.Add(new BudgetTarget(a.Id, null, $"{a.Code}  {a.Name}"));
        }

        FormTarget = Targets.FirstOrDefault(t => t == keepTarget) ?? Targets.FirstOrDefault();
        Reload();
    }

    partial void OnYearChanged(FiscalYear? value) => Reload();

    partial void OnMonthChanged(Option<int?> value) => Reload();

    private void Reload()
    {
        Rows.Clear();
        if (Year is not FiscalYear fy)
        {
            return;
        }

        IReadOnlyList<BudgetLine> lines = _books.Budgets.Utilisation(fy, Month?.Value);
        foreach (BudgetLine l in lines)
        {
            Rows.Add(new BudgetRow(l.Name, l.Kind, l.Budget.ToDisplayString(), l.Actual.ToDisplayString(),
                l.Available.IsNegative ? "-" + (-l.Available).ToDisplayString() : l.Available.ToDisplayString(), l.Percent, l.State, l.AccountId, l.GroupId));
        }

        int over = lines.Count(l => l.State == BudgetState.Over);
        int near = lines.Count(l => l.State == BudgetState.Near);
        Summary = lines.Count == 0
            ? "No budgets for this period yet."
            : over == 0 && near == 0
                ? "Everything is within budget."
                : string.Join(", ", new[] { over > 0 ? $"{over} over budget" : null, near > 0 ? $"{near} near the limit" : null }.Where(s => s is not null)) + ".";
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(IsBlank));
        OnPropertyChanged(nameof(EmptyTitle));
    }

    /// <summary>Budgets over or near the limit this month, for the dashboard.</summary>
    public IReadOnlyList<BudgetLine> Alerts()
    {
        DateOnly today = _books.Clock.Today;
        return _books.Budgets.Utilisation(FiscalYear.For(today), today.Month).Where(l => l.State != BudgetState.Ok).ToList();
    }

    [RelayCommand]
    private void Pick(BudgetRow? row)
    {
        if (row is null)
        {
            return;
        }

        FormTarget = Targets.FirstOrDefault(t => t.AccountId == row.AccountId && t.GroupId == row.GroupId) ?? FormTarget;
        FormMonth = Month;
        IsPanelOpen = true;
    }

    [RelayCommand]
    private void CopyLastYear()
    {
        if (Year is not FiscalYear fy)
        {
            return;
        }

        int copied = 0;
        if (Try(() => copied = _books.Budgets.CopyFromLastYear(fy)))
        {
            Ok(copied == 0 ? "Nothing to copy: last year has no budgets that are not already set here." : $"Copied {copied} budget(s) from FY {new FiscalYear(fy.StartYear - 1).Label}.");
            Reload();
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (Year is not FiscalYear fy || FormTarget is not BudgetTarget target)
        {
            Fail("Choose a year and a category or account.");
            return;
        }

        Money amount = Money.Zero;
        if (!string.IsNullOrWhiteSpace(FormAmount) && (!Money.TryParse(FormAmount, out amount) || amount.IsNegative))
        {
            Fail("Enter the budget amount, or 0 to remove the budget.");
            return;
        }

        if (Try(() => _books.Budgets.Set(fy, target.AccountId, target.GroupId, FormMonth.Value, amount)))
        {
            string when = FormMonth.Value is null ? $"FY {fy.Label}" : $"{FormMonth.Label} in FY {fy.Label}";
            Ok(amount.IsZero ? $"Removed the budget for {target.Label} for {when}." : $"Budget for {target.Label}: {amount.ToDisplayString()} for {when}.");
            FormAmount = string.Empty;
            IsPanelOpen = false;
            Reload();
        }
    }
}
