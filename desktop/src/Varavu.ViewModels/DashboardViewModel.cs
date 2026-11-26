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

    public override void Refresh()
    {
        FiscalYear fy = FiscalYear.For(_books.Clock.Today);
        FiscalYearRecord? rec = _books.Years.Find(fy);
        if (rec is null)
        {
            CashAndBank = Array.Empty<BalanceRow>();
            Summary = $"Nothing posted in {fy.Label} yet.";
        }
        else
        {
            // The group that holds Cash in hand (1001), whatever it has been renamed to.
            long? cashGroup = _books.Accounts.FindAccountByCode("1001")?.GroupId;
            CashAndBank = _books.Ledger.Balances(rec.Id)
                .Where(b => b.Account.GroupId == cashGroup)
                .Select(BalanceRow.From)
                .ToList();
            int count = _books.Vouchers.List(new VoucherFilter(FiscalYearId: rec.Id)).Count;
            Summary = $"{count} voucher(s) posted in {fy.Label}.";
        }

        OnPropertyChanged(nameof(CashAndBank));
        OnPropertyChanged(nameof(Summary));
    }
}

public sealed record BalanceRow(string Code, string Name, string Balance)
{
    public static BalanceRow From(AccountBalance b) =>
        new(b.Account.Code, b.Account.Name, b.Closing.ToDisplayString() + " " + b.ClosingSide);
}
