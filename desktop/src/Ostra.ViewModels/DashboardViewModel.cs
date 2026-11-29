using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

/// <summary>Placeholder dashboard (full analytics are Phase 5): cash and bank position and voucher count.</summary>
public sealed partial class DashboardViewModel : PageViewModel
{
    public override bool ShowsNewEntry => true;

    private readonly Books _books;

    public DashboardViewModel(Books books)
        : base("Dashboard")
    {
        _books = books;
    }

    public IReadOnlyList<BalanceRow> CashAndBank { get; private set; } = Array.Empty<BalanceRow>();

    private const int CashCardsShown = 6;

    [ObservableProperty]
    private bool _cashExpanded;

    /// <summary>The account cards on the dashboard: the first six, or all of them once expanded.</summary>
    public IReadOnlyList<BalanceRow> ShownCash => CashExpanded ? CashAndBank : CashAndBank.Take(CashCardsShown).ToList();

    public bool HasMoreCash => CashAndBank.Count > CashCardsShown;

    public string CashToggleText => CashExpanded ? "Show fewer" : $"Show all {CashAndBank.Count} accounts";

    public string CashHeading => CashAndBank.Count == 1 ? "CASH AND BANK  ·  1 ACCOUNT" : $"CASH AND BANK  ·  {CashAndBank.Count} ACCOUNTS";

    partial void OnCashExpandedChanged(bool value) => RefreshCash();

    [RelayCommand]
    private void ToggleCash() => CashExpanded = !CashExpanded;

    private void RefreshCash()
    {
        OnPropertyChanged(nameof(ShownCash));
        OnPropertyChanged(nameof(HasMoreCash));
        OnPropertyChanged(nameof(CashToggleText));
        OnPropertyChanged(nameof(CashHeading));
    }

    /// <summary>The figures along the top: cash and bank, income, expense, surplus.</summary>
    public IReadOnlyList<Kpi> Kpis { get; private set; } = Array.Empty<Kpi>();

    /// <summary>Income and expense for each month of the year shown, April first. Rupees, for the chart.</summary>
    public IReadOnlyList<MonthPoint> Months { get; private set; } = Array.Empty<MonthPoint>();

    /// <summary>The largest expense accounts of the year shown (at most six, the rest as "Other").</summary>
    public IReadOnlyList<CategoryPoint> TopExpenses { get; private set; } = Array.Empty<CategoryPoint>();

    /// <summary>False until something is posted; the page then shows an empty state instead of charts.</summary>
    public bool HasData { get; private set; }

    /// <summary>The total of the categories in the donut, shown in its centre.</summary>
    public string TopExpensesTotal { get; private set; } = string.Empty;

    /// <summary>The latest vouchers of the year shown (newest first, at most six), in the same form as the voucher list.</summary>
    public IReadOnlyList<VoucherRow> Recent { get; private set; } = Array.Empty<VoucherRow>();

    public bool IsEmpty => !HasData;

    /// <summary>Which year the figures belong to, for example "FY 2026-27".</summary>
    public string ShownYear { get; private set; } = string.Empty;

    /// <summary>The year is already in the sidebar; it is repeated on the page only when the page shows a different year.</summary>
    public bool ShowsOtherYear { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    /// <summary>A reminder while a year is reopened: the next year's opening balances are missing until it is closed again.</summary>
    public string Notice { get; private set; } = string.Empty;

    public bool HasNotice => Notice.Length > 0;

    /// <summary>Bills, EMIs and reminders due in the next week or overdue, and budgets near or over the limit this month.</summary>
    public IReadOnlyList<AttentionRow> Attention { get; private set; } = Array.Empty<AttentionRow>();

    public bool HasAttention => Attention.Count > 0;

    private void LoadAttention()
    {
        DateOnly today = _books.Clock.Today;
        var rows = new List<AttentionRow>();
        foreach (DueItem d in _books.Trackers.Due(today.AddDays(7)))
        {
            int days = d.DueDate.DayNumber - today.DayNumber;
            string when = days < 0 ? $"{-days} days late" : days == 0 ? "due today" : days == 1 ? "due tomorrow" : $"due {DateInput.ToDisplay(d.DueDate)}";
            rows.Add(new AttentionRow(d.Kind == "Card" ? "Card bill" : d.Kind, d.Title, (d.Amount is Money m ? m.ToDisplayString() + ", " : string.Empty) + when, days < 0));
        }

        foreach (BudgetLine b in _books.Budgets.Utilisation(FiscalYear.For(today), today.Month).Where(b => b.State != BudgetState.Ok))
        {
            rows.Add(new AttentionRow("Budget", b.Name, $"{b.Percent}% of {b.Budget.ToDisplayString()} used this month", b.State == BudgetState.Over));
        }

        Attention = rows;
        OnPropertyChanged(nameof(Attention));
        OnPropertyChanged(nameof(HasAttention));
    }

    /// <summary>A past year picked in the sidebar; null follows today.</summary>
    internal FiscalYear? ViewYear { get; set; }

    public override void Refresh()
    {
        LoadAttention();
        FiscalYear current = FiscalYear.For(_books.Clock.Today);

        // A new year has no entries until one is posted or last year is closed, so show the most
        // recent year that has entries and the balances do not vanish on 1 April.
        FiscalYearRecord? shown = _books.Years.List()
            .Where(f => ViewYear is FiscalYear picked ? f.Year == picked : f.Year.StartYear <= current.StartYear)
            .Where(f => _books.Vouchers.List(new VoucherFilter(FiscalYearId: f.Id)).Count > 0)
            .OrderByDescending(f => f.Year.StartYear)
            .FirstOrDefault();

        if (shown is null)
        {
            CashAndBank = Array.Empty<BalanceRow>();
            Recent = Array.Empty<VoucherRow>();
            Kpis = Array.Empty<Kpi>();
            Months = Array.Empty<MonthPoint>();
            TopExpenses = Array.Empty<CategoryPoint>();
            HasData = false;
            ShownYear = $"FY {(ViewYear ?? current).Label}";
            ShowsOtherYear = false;
            Summary = $"Nothing posted in {(ViewYear ?? current).Label} yet.";
        }
        else
        {
            // Every cash or bank account, including those in sub-groups (wallets, a second bank, a post office account...).
            // Accounts with money first, largest first; empty ones last.
            var groupNames = _books.Accounts.ListGroups().ToDictionary(g => g.Id, g => g.Name);
            List<AccountBalance> cash = _books.Ledger.Balances(shown.Id)
                .Where(b => _books.Accounts.IsCashOrBank(b.Account))
                .OrderBy(b => b.Net.IsZero ? 1 : 0)
                .ThenByDescending(b => b.Net.Rupees)
                .ToList();
            // The group is only worth showing on a card when the accounts are spread over more than one group.
            bool several = cash.Select(b => b.Account.GroupId).Distinct().Count() > 1;
            CashAndBank = cash.Select(b => BalanceRow.From(b, several ? groupNames.GetValueOrDefault(b.Account.GroupId, string.Empty) : string.Empty)).ToList();

            IReadOnlyList<MonthlyResult> monthly = _books.Ledger.Monthly(shown.Year);
            Money income = monthly.Aggregate(Money.Zero, (sum, m) => sum + m.Income);
            Money expense = monthly.Aggregate(Money.Zero, (sum, m) => sum + m.Expense);
            Money surplus = income - expense;
            Money cashTotal = cash.Aggregate(Money.Zero, (sum, b) => sum + b.Net);
            Kpis = new[]
            {
                new Kpi("Cash and bank", cashTotal.ToDisplayString(), $"{cash.Count} {(cash.Count == 1 ? "account" : "accounts")}, closing", cashTotal.IsNegative),
                new Kpi("Income", income.ToDisplayString(), "Total received", false, IsPositive: true),
                new Kpi("Expenses", expense.ToDisplayString(), "Total spent", false, IsOutflow: true),
                new Kpi(surplus.IsNegative ? "Deficit" : "Surplus", surplus.Abs().ToDisplayString(), "Income less expenses", surplus.IsNegative, IsPositive: !surplus.IsNegative),
            };
            var names = _books.Accounts.ListAccounts().ToDictionary(a => a.Id, a => a.Name);
            var closedYears = _books.Years.List().Where(y => y.IsClosed).Select(y => y.Id).ToHashSet();
            Recent = _books.Vouchers.List(new VoucherFilter(FiscalYearId: shown.Id))
                .Where(v => v.Type is not (VoucherType.OPN or VoucherType.CLS))
                .Reverse()
                .Take(6)
                .Select(v => VoucherListViewModel.ToRow(v, names, closedYears))
                .ToList();
            Months = monthly
                .Select(m => new MonthPoint(m.Month.ToString("MMM", System.Globalization.CultureInfo.InvariantCulture), m.Income.Rupees, m.Expense.Rupees))
                .ToList();

            var spent = _books.Ledger.ExpenseByAccount(shown.Year);
            var top = spent.Take(6).Select(e => new CategoryPoint(e.Account.Name, e.Spent.Rupees) { AmountText = e.Spent.ToDisplayString() }).ToList();
            decimal rest = spent.Skip(6).Sum(e => e.Spent.Rupees);
            if (rest > 0)
            {
                top.Add(new CategoryPoint("Other", rest) { AmountText = Money.FromRupees(rest).ToDisplayString() });
            }

            decimal total = top.Sum(c => c.Amount);
            TopExpenses = top.Select(c => c with { Share = total == 0 ? "0%" : (c.Amount / total * 100m).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%" }).ToList();
            TopExpensesTotal = Money.FromRupees(total).ToDisplayString();
            HasData = true;
            ShownYear = $"FY {shown.Label}";
            ShowsOtherYear = ViewYear is null && shown.Year != current;
            int count = _books.Vouchers.List(new VoucherFilter(FiscalYearId: shown.Id)).Count;
            Summary = shown.Year == current
                ? $"{count} {(count == 1 ? "entry" : "entries")} posted."
                : ViewYear is not null
                ? $"{count} {(count == 1 ? "entry" : "entries")} posted in {shown.Label}."
                : $"Nothing posted in {current.Label} yet. Showing the closing position of {shown.Label} ({count} {(count == 1 ? "entry" : "entries")}); close {shown.Label} on the Close the year page to carry its balances into {current.Label}.";
        }

        IReadOnlyList<FiscalYear> reopened = _books.YearEnd.ReopenedYears();
        Notice = reopened.Count == 0
            ? string.Empty
            : $"{string.Join(", ", reopened.Select(y => y.Label))} {(reopened.Count == 1 ? "is" : "are")} reopened. Starting balances of the following year are missing until you close it again on the Close the year page.";
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(CashAndBank));
        RefreshCash();
        OnPropertyChanged(nameof(Recent));
        OnPropertyChanged(nameof(Kpis));
        OnPropertyChanged(nameof(Months));
        OnPropertyChanged(nameof(TopExpenses));
        OnPropertyChanged(nameof(TopExpensesTotal));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsFirstRun));
        OnPropertyChanged(nameof(IsEmptyYear));
        OnPropertyChanged(nameof(EmptyYearTitle));
        OnPropertyChanged(nameof(ShownYear));
        OnPropertyChanged(nameof(ShowsOtherYear));
        OnPropertyChanged(nameof(Summary));
    }
}

public sealed record AttentionRow(string Kind, string Title, string Detail, bool IsUrgent);

public sealed record Kpi(string Label, string Value, string Note, bool IsNegative, bool IsPositive = false, bool IsOutflow = false)
{
    /// <summary>Money out and deficits show red.</summary>
    public bool IsRed => IsNegative || IsOutflow;
}

public sealed record MonthPoint(string Label, decimal Income, decimal Expense);

public sealed record CategoryPoint(string Name, decimal Amount)
{
    /// <summary>Share of the total, as text for the legend ("62%").</summary>
    public string Share { get; init; } = string.Empty;

    /// <summary>The amount as Indian-format text for the legend.</summary>
    public string AmountText { get; init; } = string.Empty;
}

public sealed record BalanceRow(string Code, string Name, string Balance, string Group = "")
{
    /// <summary>"1101 · Cash and bank": the code, and the group when it is worth saying.</summary>
    public string Caption => Group.Length == 0 ? Code : $"{Code}  ·  {Group}";

    /// <summary>The balance without the Dr/Cr suffix: a normal balance is just the amount, a reversed one says so.</summary>
    public string Display { get; init; } = string.Empty;

    public static BalanceRow From(AccountBalance b, string group = "") =>
        new(b.Account.Code, b.Account.Name, b.Closing.ToDisplayString() + " " + b.ClosingSide, group)
        {
            Display = b.Closing.IsZero ? b.Closing.ToDisplayString() : b.ClosingSide == b.Account.NormalSide ? b.Closing.ToDisplayString() : b.Closing.ToDisplayString() + " reversed",
        };
}
