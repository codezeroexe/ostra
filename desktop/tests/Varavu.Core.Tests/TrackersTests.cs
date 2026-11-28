using Varavu.Core.Domain;
using Varavu.Core.Services;
using static Varavu.Core.Tests.TestBooks;

namespace Varavu.Core.Tests;

public class TrackersTests
{
    [Theory]
    [InlineData("2026-01-31", Frequency.Monthly, 31, "2026-02-28")]
    [InlineData("2026-02-28", Frequency.Monthly, 31, "2026-03-31")]
    [InlineData("2026-11-05", Frequency.Quarterly, 5, "2027-02-05")]
    [InlineData("2026-11-05", Frequency.Weekly, 5, "2026-11-12")]
    [InlineData("2026-11-05", Frequency.Yearly, 5, "2027-11-05")]
    public void Next_due_date_keeps_the_day_of_month(string from, Frequency f, int anchor, string expected)
    {
        Assert.Equal(DateInput.FromStorage(expected), f.Next(DateInput.FromStorage(from), anchor));
    }

    [Fact]
    public void Loan_counts_instalments_and_moves_the_due_date_when_paid()
    {
        using Books books = Create();
        Loan loan = books.Trackers.SaveLoan(null, "Home loan", "SBI", Rs(1800000), Rs(23456), 850, Frequency.Monthly,
            new DateOnly(2026, 5, 5), new DateOnly(2027, 4, 5), books.Id("2001"), string.Empty);
        Assert.Equal(12, loan.InstalmentsTotal);
        Assert.Equal(new DateOnly(2026, 5, 5), loan.NextDue);
        Assert.Equal("8.5%", loan.RateText);

        loan = books.Trackers.RecordLoanPayment(loan.Id, new DateOnly(2026, 5, 4));
        Assert.Equal(1, loan.InstalmentsPaid);
        Assert.Equal(new DateOnly(2026, 6, 5), loan.NextDue);
        Assert.Equal(Rs(23456 * 11), loan.AmountLeft);

        books.Trackers.UndoLastLoanPayment(loan.Id);
        Assert.Equal(new DateOnly(2026, 5, 5), books.Trackers.ListLoans().Single().NextDue);
        Assert.Empty(books.Vouchers.List(new VoucherFilter()));
    }

    [Fact]
    public void Loan_draft_is_balanced_and_not_posted()
    {
        using Books books = Create();
        Loan loan = books.Trackers.SaveLoan(null, "Car loan", "HDFC", Rs(500000), Rs(10000), null, Frequency.Monthly,
            new DateOnly(2026, 5, 5), new DateOnly(2028, 4, 5), null, string.Empty);
        Assert.Throws<MasterDataException>(() => Trackers.DraftFor(loan, books.Id("1101"), Nov26));
        loan = books.Trackers.SaveLoan(loan.Id, "Car loan", "HDFC", Rs(500000), Rs(10000), null, Frequency.Monthly,
            new DateOnly(2026, 5, 5), new DateOnly(2028, 4, 5), books.Id("2001"), string.Empty);
        VoucherDraft draft = Trackers.DraftFor(loan, books.Id("1101"), Nov26);
        Assert.True(draft.IsBalanced);
        Assert.Empty(books.Vouchers.List(new VoucherFilter()));
    }

    [Fact]
    public void Recurring_item_rolls_forward_and_ends()
    {
        using Books books = Create();
        RecurringItem rent = books.Trackers.SaveRecurring(null, "Rent", false, Rs(15000), Frequency.Monthly, new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), books.Id("5101"), string.Empty);
        rent = books.Trackers.RecordRecurring(rent.Id, new DateOnly(2026, 11, 1));
        Assert.Equal(new DateOnly(2026, 12, 1), rent.NextDue);
        rent = books.Trackers.RecordRecurring(rent.Id, new DateOnly(2026, 12, 1));
        Assert.Null(rent.NextDue);
        Assert.Throws<MasterDataException>(() => books.Trackers.RecordRecurring(rent.Id, Nov26));
        Assert.Equal(2, books.Trackers.RecurringPayments(rent.Id).Count);
    }

    [Fact]
    public void Card_statement_tracks_payments_and_status()
    {
        using Books books = Create();
        CreditCard card = books.Trackers.SaveCard(null, "HDFC Millennia", 18, 7, Rs(100000), books.Id("2101"), string.Empty);
        Assert.Equal(new DateOnly(2026, 12, 7), Trackers.DueAfter(new DateOnly(2026, 11, 18), card.DueDay));
        Assert.Throws<MasterDataException>(() => books.Trackers.SaveCard(null, "HDFC Millennia", 1, 1, null, null, string.Empty));

        CardStatement s = books.Trackers.AddStatement(card.Id, new DateOnly(2026, 11, 18), new DateOnly(2026, 12, 7), Rs(12500), Rs(625));
        Assert.Equal("Unpaid", s.Status);
        s = books.Trackers.PayStatement(s.Id, Rs(1000));
        Assert.Equal("Minimum paid", s.Status);
        Assert.Equal(Rs(11500), s.Outstanding);
        s = books.Trackers.PayStatement(s.Id, Rs(11500));
        Assert.Equal("Paid", s.Status);
        Assert.Throws<MasterDataException>(() => books.Trackers.AddStatement(card.Id, new DateOnly(2026, 11, 18), new DateOnly(2026, 12, 7), Rs(1), Rs(2)));
    }

    [Fact]
    public void Due_list_brings_together_reminders_emis_recurring_and_cards()
    {
        using Books books = Create();
        books.Trackers.SaveReminder(null, "Renew car insurance", new DateOnly(2026, 11, 20), Rs(9800), "Insurance", string.Empty);
        Reminder later = books.Trackers.SaveReminder(null, "Property tax", new DateOnly(2027, 1, 15), null, "Tax", string.Empty);
        books.Trackers.SaveLoan(null, "Home loan", "SBI", Rs(1800000), Rs(23456), null, Frequency.Monthly, new DateOnly(2026, 12, 5), new DateOnly(2036, 11, 5), null, string.Empty);
        books.Trackers.SaveRecurring(null, "Netflix", false, Rs(649), Frequency.Monthly, new DateOnly(2026, 11, 28), null, null, string.Empty);
        CreditCard card = books.Trackers.SaveCard(null, "Amex", 18, 7, null, null, string.Empty);
        books.Trackers.AddStatement(card.Id, new DateOnly(2026, 11, 18), new DateOnly(2026, 12, 7), Rs(5000), Rs(250));

        var due = books.Trackers.Due(Nov26.AddDays(14));
        Assert.Equal(new[] { "Renew car insurance", "Netflix", "Home loan", "Amex bill" }, due.Select(d => d.Title));
        Assert.True(due[0].IsOverdue(Nov26));

        books.Trackers.SetReminderDone(due[0].SourceId, true);
        Assert.Equal(3, books.Trackers.Due(Nov26.AddDays(14)).Count);
        Assert.Contains(books.Trackers.Due(new DateOnly(2027, 2, 1)), d => d.SourceId == later.Id && d.Kind == "Reminder");
    }
}

public class BudgetsTests
{
    [Fact]
    public void Utilisation_compares_actual_with_budget_net_of_refunds()
    {
        using Books books = Create();
        var fy = new FiscalYear(2026);
        books.Openings.Set(books.Id("1101"), fy, Rs(100000), Side.Dr);
        books.Openings.Post(fy);
        books.Budgets.Set(fy, books.Id("5102"), null, null, Rs(60000));
        books.Budgets.Set(fy, books.Id("5102"), null, 11, Rs(4000));
        AccountGroup utilities = books.Accounts.ListGroups().Single(g => g.Name == "Utilities");
        books.Budgets.Set(fy, null, utilities.Id, null, Rs(2000));

        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 3), "Groceries",
            DraftLine.Dr(books.Id("5102"), Rs(3800)), DraftLine.Cr(books.Id("1101"), Rs(3800))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 4), "Power and water",
            DraftLine.Dr(books.Id("5201"), Rs(1900)), DraftLine.Dr(books.Id("5202"), Rs(300)), DraftLine.Cr(books.Id("1101"), Rs(2200))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 9), "Refund from shop",
            DraftLine.Dr(books.Id("1101"), Rs(300)), DraftLine.Cr(books.Id("5102"), Rs(300))));

        var month = books.Budgets.Utilisation(fy, 11);
        BudgetLine groceries = month.Single(l => l.AccountId == books.Id("5102"));
        Assert.Equal(Rs(4000), groceries.Budget);
        Assert.Equal(Rs(3500), groceries.Actual);
        Assert.Equal(87, groceries.Percent);
        Assert.Equal(BudgetState.Ok, groceries.State);

        BudgetLine utils = month.Single(l => l.GroupId == utilities.Id);
        Assert.Equal(Rs(166.66m), utils.Budget);
        Assert.Equal(BudgetState.Over, utils.State);
        Assert.Equal(utils, month[0]);

        var year = books.Budgets.Utilisation(fy);
        Assert.Equal(Rs(60000), year.Single(l => l.AccountId == books.Id("5102")).Budget);
        Assert.Equal(BudgetState.Over, year.Single(l => l.GroupId == utilities.Id).State);

        books.Budgets.Set(fy, books.Id("5102"), null, null, Money.Zero);
        Assert.Single(books.Budgets.List(fy), b => b.AccountId == books.Id("5102"));
        Assert.Throws<MasterDataException>(() => books.Budgets.Set(fy, null, null, null, Rs(1)));
    }
}
