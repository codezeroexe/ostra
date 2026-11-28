using Varavu.Core.Data;
using Varavu.Core.Domain;
using Varavu.Core.Services;
using static Varavu.Core.Tests.TestBooks;

namespace Varavu.Core.Tests;

public class YearEndTests
{
    private static readonly FiscalYear Fy = new(2026);

    /// <summary>Cash 5,000 and bank 2,00,000 at the start, pension 42,000 in, groceries 450 and rent 6,000 out. Clock set after the year ends.</summary>
    private static Books Year()
    {
        Books b = Create();
        b.Openings.Set(b.Id("1001"), Fy, Rs(5000), Side.Dr);
        b.Openings.Set(b.Id("1101"), Fy, Rs(200000), Side.Dr);
        b.Openings.Post(Fy);
        b.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 1), "Pension",
            DraftLine.Dr(b.Id("1101"), Rs(42000), PaymentMode.Bank), DraftLine.Cr(b.Id("4002"), Rs(42000))));
        b.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 5), "Groceries",
            DraftLine.Dr(b.Id("5102"), Rs(450)), DraftLine.Cr(b.Id("1001"), Rs(450), PaymentMode.Cash)));
        ((FixedClock)b.Clock).UtcNow = new DateTime(2027, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        return b;
    }

    [Fact]
    public void Preview_shows_surplus_and_new_capital_and_writes_nothing()
    {
        using Books b = Year();
        int before = b.Vouchers.List(new VoucherFilter(IncludeVoid: true)).Count;
        YearEndPreview p = b.YearEnd.Preview(Fy);

        Assert.True(p.CanClose);
        Assert.Equal(Rs(42000), p.TotalIncome);
        Assert.Equal(Rs(450), p.TotalExpense);
        Assert.Equal(Rs(41550), p.Surplus);
        Assert.Equal(Rs(205000), p.CapitalBefore);
        Assert.Equal(Rs(246550), p.CapitalAfter);
        Assert.Equal(Side.Cr, p.CapitalAfterSide);
        Assert.Equal(before, b.Vouchers.List(new VoucherFilter(IncludeVoid: true)).Count);
        Assert.False(b.Years.Find(Fy)!.IsClosed);
    }

    [Fact]
    public void Close_zeroes_income_and_expense_carries_balances_and_locks_the_year()
    {
        using Books b = Year();
        b.YearEnd.Close(Fy);

        Assert.True(b.Years.Find(Fy)!.IsClosed);
        long fy1 = b.Years.Find(Fy)!.Id;
        long fy2 = b.Years.Find(Fy.Next)!.Id;
        Assert.True(b.Ledger.Balances(fy1).Where(x => x.Nature is GroupNature.Income or GroupNature.Expense).All(x => x.Net.IsZero));

        Assert.Equal(Rs(246550), b.Ledger.Balance(b.Id("3001"), fy2).Net.Abs());
        Assert.Equal(Rs(4550), b.Ledger.Balance(b.Id("1001"), fy2).Net);
        Assert.Equal(Rs(242000), b.Ledger.Balance(b.Id("1101"), fy2).Net);
        Assert.True(b.Ledger.Balance(b.Id("5102"), fy2).Net.IsZero);
        Assert.Equal(b.Ledger.Balance(b.Id("1001"), fy1).Net, b.Ledger.Balance(b.Id("1001"), fy2).Net);

        Voucher cls = b.Vouchers.List(new VoucherFilter(Type: VoucherType.CLS)).Single();
        Assert.Equal(new DateOnly(2027, 3, 31), cls.Date);
        Voucher opn = b.Vouchers.List(new VoucherFilter(Type: VoucherType.OPN)).Single(v => v.FiscalYearId == fy2);
        Assert.Equal(new DateOnly(2027, 4, 1), opn.Date);
        Assert.Equal("OPN/2027-28/00001", opn.Number);

        Assert.ThrowsAny<Exception>(() => b.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2027, 3, 30), "late",
            DraftLine.Dr(b.Id("5102"), Rs(10)), DraftLine.Cr(b.Id("1001"), Rs(10)))));
        Assert.Contains(b.Audit.List("fiscal_years"), a => a.Action == "close");
    }

    [Fact]
    public void A_deficit_goes_against_capital()
    {
        using Books b = Create();
        b.Openings.Set(b.Id("1001"), Fy, Rs(5000), Side.Dr);
        b.Openings.Post(Fy);
        b.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 5), "Groceries",
            DraftLine.Dr(b.Id("5102"), Rs(450)), DraftLine.Cr(b.Id("1001"), Rs(450), PaymentMode.Cash)));
        ((FixedClock)b.Clock).UtcNow = new DateTime(2027, 4, 2, 10, 0, 0, DateTimeKind.Utc);

        YearEndPreview p = b.YearEnd.Preview(Fy);
        Assert.True(p.IsDeficit);
        Assert.Equal(Rs(450), p.Surplus.Abs());
        b.YearEnd.Close(Fy);
        Assert.Equal(Rs(4550), b.Ledger.Balance(b.Id("3001"), b.Years.Find(Fy.Next)!.Id).Net.Abs());
    }

    [Fact]
    public void Cannot_close_before_the_year_has_ended_or_twice()
    {
        using Books b = Year();
        ((FixedClock)b.Clock).UtcNow = new DateTime(2027, 3, 31, 10, 0, 0, DateTimeKind.Utc);
        YearEndPreview early = b.YearEnd.Preview(Fy);
        Assert.False(early.CanClose);
        Assert.Contains("not ended", early.BlockedReason, StringComparison.Ordinal);
        Assert.Throws<MasterDataException>(() => b.YearEnd.Close(Fy));

        ((FixedClock)b.Clock).UtcNow = new DateTime(2027, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        b.YearEnd.Close(Fy);
        Assert.Throws<MasterDataException>(() => b.YearEnd.Close(Fy));
    }

    [Fact]
    public void Opening_balances_of_the_next_year_are_locked_while_the_close_stands()
    {
        using Books b = Year();
        b.YearEnd.Close(Fy);
        MasterDataException ex = Assert.Throws<MasterDataException>(() => b.Openings.Set(b.Id("1001"), Fy.Next, Rs(1), Side.Dr));
        Assert.Contains("carried forward", ex.Message, StringComparison.Ordinal);
        Assert.Throws<MasterDataException>(() => b.Openings.Post(Fy.Next));
        Assert.True(b.Openings.Summary(Fy.Next).CarriedForward);
        Assert.False(b.Openings.Summary(Fy.Next).HasUnpostedChanges);
    }

    [Fact]
    public void Reopen_voids_both_vouchers_unlocks_and_can_close_again()
    {
        using Books b = Year();
        b.YearEnd.Close(Fy);
        Assert.Throws<MasterDataException>(() => b.YearEnd.Reopen(Fy, " "));
        b.YearEnd.Reopen(Fy, "Missed a March bill");

        Assert.False(b.Years.Find(Fy)!.IsClosed);
        Assert.Empty(b.Vouchers.List(new VoucherFilter(Type: VoucherType.CLS)));
        Assert.Equal(Rs(450), b.Ledger.Balance(b.Id("5102"), b.Years.Find(Fy)!.Id).Net);
        Assert.True(b.Ledger.Balance(b.Id("1001"), b.Years.Find(Fy.Next)!.Id).Net.IsZero);
        Assert.Contains(b.Audit.List("fiscal_years"), a => a.Action == "reopen");

        b.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2027, 3, 30), "Missed bill",
            DraftLine.Dr(b.Id("5201"), Rs(1000)), DraftLine.Cr(b.Id("1001"), Rs(1000), PaymentMode.Cash)));
        b.YearEnd.Close(Fy);
        Assert.Equal(Rs(3550), b.Ledger.Balance(b.Id("1001"), b.Years.Find(Fy.Next)!.Id).Net);
        Assert.Equal("OPN/2027-28/00002", b.Vouchers.List(new VoucherFilter(Type: VoucherType.OPN)).Single(v => v.FiscalYearId == b.Years.Find(Fy.Next)!.Id).Number);
    }

    [Fact]
    public void Next_year_must_not_already_have_opening_balances_and_the_earlier_year_closes_first()
    {
        using Books b = Year();
        b.Openings.Set(b.Id("1001"), Fy.Next, Rs(1), Side.Dr);
        Assert.Contains("already has starting", b.YearEnd.Preview(Fy).BlockedReason, StringComparison.Ordinal);

        using Books c = Year();
        c.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2027, 4, 10), "April",
            DraftLine.Dr(c.Id("5102"), Rs(10)), DraftLine.Cr(c.Id("1001"), Rs(10), PaymentMode.Cash)));
        ((FixedClock)c.Clock).UtcNow = new DateTime(2028, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        Assert.Contains("Close 2026-27 first", c.YearEnd.Preview(Fy.Next).BlockedReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Reopening_reports_next_year_entries_and_remembers_the_year_is_reopened()
    {
        using Books b = Year();
        b.YearEnd.Close(Fy);
        Assert.Equal(0, b.YearEnd.NextYearVoucherCount(Fy));
        b.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2027, 4, 3), "April",
            DraftLine.Dr(b.Id("5102"), Rs(300)), DraftLine.Cr(b.Id("1001"), Rs(300), PaymentMode.Cash)));
        Assert.Equal(1, b.YearEnd.NextYearVoucherCount(Fy));
        Assert.Empty(b.YearEnd.ReopenedYears());

        b.YearEnd.Reopen(Fy, "Fix March");
        Assert.Equal(new[] { Fy }, b.YearEnd.ReopenedYears());
        b.YearEnd.Close(Fy);
        Assert.Empty(b.YearEnd.ReopenedYears());
    }

    [Fact]
    public void An_earlier_year_cannot_be_reopened_while_the_later_year_is_closed()
    {
        using Books b = Year();
        b.YearEnd.Close(Fy);
        ((FixedClock)b.Clock).UtcNow = new DateTime(2028, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        b.YearEnd.Close(Fy.Next);

        YearEndPreview p = b.YearEnd.Preview(Fy);
        Assert.True(p.IsClosed);
        Assert.False(p.CanReopen);
        Assert.Contains("Reopen 2027-28 first", p.BlockedReason, StringComparison.Ordinal);

        b.YearEnd.Reopen(Fy.Next, "check");
        Assert.True(b.YearEnd.Preview(Fy).CanReopen);
    }

    [Fact]
    public void Monthly_totals_leave_out_openings_and_the_year_end_close()
    {
        using Books b = Year();
        b.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 12, 3), "Electricity",
            DraftLine.Dr(b.Id("5201"), Rs(1830)), DraftLine.Cr(b.Id("1101"), Rs(1830), PaymentMode.Upi)));

        IReadOnlyList<MonthlyResult> before = b.Ledger.Monthly(Fy);
        Assert.Equal(12, before.Count);
        Assert.Equal(new DateOnly(2026, 4, 1), before[0].Month);
        Assert.Equal(new DateOnly(2027, 3, 1), before[11].Month);
        MonthlyResult nov = before.Single(m => m.Month == new DateOnly(2026, 11, 1));
        Assert.Equal(Rs(42000), nov.Income);
        Assert.Equal(Rs(450), nov.Expense);
        Assert.Equal(Rs(1830), before.Single(m => m.Month == new DateOnly(2026, 12, 1)).Expense);
        Assert.All(before.Where(m => m.Month.Month is 4), m => Assert.True(m.Income.IsZero && m.Expense.IsZero));

        b.YearEnd.Close(Fy);
        Assert.Equal(before, b.Ledger.Monthly(Fy));

        var spent = b.Ledger.ExpenseByAccount(Fy);
        Assert.Equal(new[] { "Electricity", "Groceries" }, spent.Select(e => e.Account.Name).ToArray());
        Assert.Equal(Rs(1830), spent[0].Spent);
    }
}
