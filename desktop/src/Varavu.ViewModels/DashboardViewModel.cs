using Varavu.Core;
using Varavu.Core.Domain;
using Varavu.Core.Services;

namespace Varavu.ViewModels;

/// <summary>Placeholder dashboard (full analytics are Phase 5): cash and bank position and voucher count.</summary>
public sealed partial class DashboardViewModel : PageViewModel
{
    private readonly Books _books;

    public DashboardViewModel(Books books)
        : base("Dashboard")
    {
        _books = books;
    }

    public IReadOnlyList<BalanceRow> CashAndBank { get; private set; } = Array.Empty<BalanceRow>();

    /// <summary>The figures along the top: cash and bank, income, expense, surplus.</summary>
    public IReadOnlyList<Kpi> Kpis { get; private set; } = Array.Empty<Kpi>();

    /// <summary>Income and expense for each month of the year shown, April first. Rupees, for the chart.</summary>
    public IReadOnlyList<MonthPoint> Months { get; private set; } = Array.Empty<MonthPoint>();

    /// <summary>The largest expense accounts of the year shown (at most six, the rest as "Other").</summary>
    public IReadOnlyList<CategoryPoint> TopExpenses { get; private set; } = Array.Empty<CategoryPoint>();

    /// <summary>False until something is posted; the page then shows an empty state instead of charts.</summary>
    public bool HasData { get; private set; }

    public bool IsEmpty => !HasData;

    /// <summary>Which year the figures belong to, for example "FY 2026-27".</summary>
    public string ShownYear { get; private set; } = string.Empty;

    public string Summary { get; private set; } = string.Empty;

    /// <summary>A reminder while a year is reopened: the next year's opening balances are missing until it is closed again.</summary>
    public string Notice { get; private set; } = string.Empty;

    public bool HasNotice => Notice.Length > 0;

    public override void Refresh()
    {
        FiscalYear current = FiscalYear.For(_books.Clock.Today);

        // Year-end close is not built yet, so a new year starts empty. Until it is, show the most
        // recent year that has entries, so the balances do not vanish on 1 April.
        FiscalYearRecord? shown = _books.Years.List()
            .Where(f => f.Year.StartYear <= current.StartYear)
            .Where(f => _books.Vouchers.List(new VoucherFilter(FiscalYearId: f.Id)).Count > 0)
            .OrderByDescending(f => f.Year.StartYear)
            .FirstOrDefault();

        if (shown is null)
        {
            CashAndBank = Array.Empty<BalanceRow>();
            Kpis = Array.Empty<Kpi>();
            Months = Array.Empty<MonthPoint>();
            TopExpenses = Array.Empty<CategoryPoint>();
            HasData = false;
            ShownYear = $"FY {current.Label}";
            Summary = $"Nothing posted in {current.Label} yet.";
        }
        else
        {
            long? cashGroup = _books.Accounts.FindAccountByCode("1001")?.GroupId;
            List<AccountBalance> cash = _books.Ledger.Balances(shown.Id)
                .Where(b => b.Account.GroupId == cashGroup)
                .ToList();
            CashAndBank = cash.Select(BalanceRow.From).ToList();

            IReadOnlyList<MonthlyResult> monthly = _books.Ledger.Monthly(shown.Year);
            Money income = monthly.Aggregate(Money.Zero, (sum, m) => sum + m.Income);
            Money expense = monthly.Aggregate(Money.Zero, (sum, m) => sum + m.Expense);
            Money surplus = income - expense;
            Money cashTotal = cash.Aggregate(Money.Zero, (sum, b) => sum + b.Net);
            Kpis = new[]
            {
                new Kpi("Cash and bank", cashTotal.ToDisplayString(), $"{cash.Count} account(s), closing", cashTotal.IsNegative),
                new Kpi("Income", income.ToDisplayString(), $"FY {shown.Label}", false),
                new Kpi("Expenses", expense.ToDisplayString(), $"FY {shown.Label}", false),
                new Kpi(surplus.IsNegative ? "Deficit" : "Surplus", surplus.Abs().ToDisplayString(), "Income less expenses", surplus.IsNegative),
            };
            Months = monthly
                .Select(m => new MonthPoint(m.Month.ToString("MMM", System.Globalization.CultureInfo.InvariantCulture), m.Income.Rupees, m.Expense.Rupees))
                .ToList();

            var spent = _books.Ledger.ExpenseByAccount(shown.Year);
            var top = spent.Take(6).Select(e => new CategoryPoint(e.Account.Name, e.Spent.Rupees)).ToList();
            decimal rest = spent.Skip(6).Sum(e => e.Spent.Rupees);
            if (rest > 0)
            {
                top.Add(new CategoryPoint("Other", rest));
            }

            TopExpenses = top;
            HasData = true;
            ShownYear = $"FY {shown.Label}";
            int count = _books.Vouchers.List(new VoucherFilter(FiscalYearId: shown.Id)).Count;
            Summary = shown.Year == current
                ? $"{count} voucher(s) posted in {current.Label}."
                : $"Nothing posted in {current.Label} yet. Showing the closing position of {shown.Label} ({count} voucher(s)); close {shown.Label} on the Year-end close page to carry its balances into {current.Label}.";
        }

        IReadOnlyList<FiscalYear> reopened = _books.YearEnd.ReopenedYears();
        Notice = reopened.Count == 0
            ? string.Empty
            : $"{string.Join(", ", reopened.Select(y => y.Label))} {(reopened.Count == 1 ? "is" : "are")} reopened. Opening balances of the following year are missing until you close it again on the Year-end close page.";
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(CashAndBank));
        OnPropertyChanged(nameof(Kpis));
        OnPropertyChanged(nameof(Months));
        OnPropertyChanged(nameof(TopExpenses));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShownYear));
        OnPropertyChanged(nameof(Summary));
    }
}

public sealed record Kpi(string Label, string Value, string Note, bool IsNegative);

public sealed record MonthPoint(string Label, decimal Income, decimal Expense);

public sealed record CategoryPoint(string Name, decimal Amount);

public sealed record BalanceRow(string Code, string Name, string Balance)
{
    public static BalanceRow From(AccountBalance b) =>
        new(b.Account.Code, b.Account.Name, b.Closing.ToDisplayString() + " " + b.ClosingSide);
}
