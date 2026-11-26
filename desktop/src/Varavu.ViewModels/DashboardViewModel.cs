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
            Summary = $"Nothing posted in {current.Label} yet.";
        }
        else
        {
            long? cashGroup = _books.Accounts.FindAccountByCode("1001")?.GroupId;
            CashAndBank = _books.Ledger.Balances(shown.Id)
                .Where(b => b.Account.GroupId == cashGroup)
                .Select(BalanceRow.From)
                .ToList();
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
        OnPropertyChanged(nameof(Summary));
    }
}

public sealed record BalanceRow(string Code, string Name, string Balance)
{
    public static BalanceRow From(AccountBalance b) =>
        new(b.Account.Code, b.Account.Name, b.Closing.ToDisplayString() + " " + b.ClosingSide);
}
