using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using Ostra.ViewModels;

namespace Ostra.ViewModels.Tests;

public class PlannerViewModelTests
{
    internal static Option<PlannerSection> SectionOf(PlannerViewModel vm, PlannerSection s) => vm.Sections.Single(o => o.Value == s);

    [Fact]
    public void Loan_added_on_the_form_shows_its_emi_and_marking_paid_moves_the_next_due_date()
    {
        using Books books = Helpers.NewBooks();
        var vm = new PlannerViewModel(books, (_, _) => { });
        vm.SelectedSection = SectionOf(vm, PlannerSection.Loans);
        vm.FormName = "Car loan";
        vm.FormOther = "SBI";
        vm.FormSecondAmount = "5,00,000";
        vm.FormAmount = "10,500";
        vm.FormRate = "9.5";
        vm.FormStart = "05/11/2026";
        vm.FormEnd = "05/10/2031";
        vm.SaveCommand.Execute(null);
        Assert.False(vm.StatusIsError, vm.Status);

        PlannerRow row = Assert.Single(vm.Rows);
        Assert.Contains("0 of 60 paid", row.Detail, StringComparison.Ordinal);
        Assert.True(row.IsOverdue);
        Assert.StartsWith("05/11/2026", row.When, StringComparison.Ordinal);

        vm.MarkCommand.Execute(row);
        row = Assert.Single(vm.Rows);
        Assert.Contains("1 of 60 paid", row.Detail, StringComparison.Ordinal);
        Assert.StartsWith("05/12/2026", row.When, StringComparison.Ordinal);
        Assert.Empty(books.Vouchers.List(new VoucherFilter()));
    }

    [Fact]
    public void Make_entry_needs_a_linked_account_then_opens_a_draft_and_marks_paid_only_when_posted()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        VoucherDraft? opened = null;
        Action? onPosted = null;
        var vm = new PlannerViewModel(books, (d, a) => { opened = d; onPosted = a; });
        vm.SelectedSection = SectionOf(vm, PlannerSection.Recurring);
        vm.FormName = "Electricity";
        vm.FormAmount = "1,800";
        vm.FormStart = "20/11/2026";
        vm.SaveCommand.Execute(null);
        PlannerRow row = Assert.Single(vm.Rows);

        vm.MakeEntryCommand.Execute(row);
        Assert.True(vm.StatusIsError);
        Assert.Null(opened);

        vm.EditCommand.Execute(row);
        vm.FormAccount = vm.Accounts.First(a => a.Code == "5102");
        vm.SaveCommand.Execute(null);
        row = Assert.Single(vm.Rows);
        vm.PayFrom = vm.MoneyAccounts.Single(a => a.Code == "1101");
        vm.MakeEntryCommand.Execute(row);

        Assert.NotNull(opened);
        Assert.Equal(VoucherType.PMT, opened!.Type);
        Assert.Equal(books.Id("5102"), opened.Lines[0].AccountId);
        Assert.Equal(books.Id("1101"), opened.Lines[1].AccountId);
        Assert.Empty(books.Trackers.RecurringPayments(row.Id));

        onPosted!();
        Assert.Single(books.Trackers.RecurringPayments(row.Id));
        Assert.StartsWith("20/12/2026", Assert.Single(vm.Rows).When, StringComparison.Ordinal);
    }

    [Fact]
    public void Card_statement_shows_on_due_soon_and_part_payment_leaves_the_rest_owed()
    {
        using Books books = Helpers.NewBooks();
        var vm = new PlannerViewModel(books, (_, _) => { });
        vm.SelectedSection = SectionOf(vm, PlannerSection.Cards);
        vm.CardFormKind = vm.CardFormKinds[1];
        vm.FormName = "HDFC Regalia";
        vm.FormStatementDay = "15";
        vm.FormDueDay = "5";
        vm.SaveCommand.Execute(null);
        Assert.False(vm.StatusIsError, vm.Status);

        vm.CardFormKind = vm.CardFormKinds[0];
        Assert.Equal("HDFC Regalia", vm.FormCard!.Name);
        vm.FormStart = "15/11/2026";
        vm.FormAmount = "24,000";
        vm.FormSecondAmount = "1,200";
        vm.SaveCommand.Execute(null);
        Assert.False(vm.StatusIsError, vm.Status);

        vm.SelectedSection = SectionOf(vm, PlannerSection.Due);
        PlannerRow due = Assert.Single(vm.Rows);
        Assert.Equal(PlannerViewModel.KindStatement, due.Kind);
        Assert.StartsWith("05/12/2026", due.When, StringComparison.Ordinal);

        vm.PayAmountText = "10,000";
        vm.MarkCommand.Execute(due);
        due = Assert.Single(vm.Rows);
        Assert.Equal("₹14,000.00", due.Amount);
    }

    [Fact]
    public void Reminder_done_drops_off_due_soon_and_bad_input_is_explained()
    {
        using Books books = Helpers.NewBooks();
        var vm = new PlannerViewModel(books, (_, _) => { });
        vm.SelectedSection = SectionOf(vm, PlannerSection.Reminders);
        vm.FormName = "Renew car insurance";
        vm.FormStart = "31/02/2026";
        vm.SaveCommand.Execute(null);
        Assert.True(vm.StatusIsError);
        Assert.Empty(vm.Rows);

        vm.FormStart = "28/11/2026";
        vm.SaveCommand.Execute(null);
        vm.SelectedSection = SectionOf(vm, PlannerSection.Due);
        PlannerRow due = Assert.Single(vm.Rows);
        Assert.Contains("(in 2 days)", due.When, StringComparison.Ordinal);
        vm.MarkCommand.Execute(due);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void Posting_the_planner_draft_in_the_main_window_marks_the_emi_paid()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        Loan loan = books.Trackers.SaveLoan(null, "Home loan", "SBI", Helpers.Rs(3000000), Helpers.Rs(25000), 850, Frequency.Monthly,
            new DateOnly(2026, 11, 10), new DateOnly(2046, 10, 10), books.Id("2001"), string.Empty);
        var main = new MainViewModel(books);
        main.SelectedPage = main.Planner;
        main.Planner.SelectedSection = SectionOf(main.Planner, PlannerSection.Loans);
        main.Planner.PayFrom = main.Planner.MoneyAccounts.Single(a => a.Code == "1001");
        main.Planner.MakeEntryCommand.Execute(main.Planner.Rows.Single());
        Assert.True(main.IsEntryOpen);

        main.Entry.AskPostCommand.Execute(null);
        main.Entry.ConfirmPostCommand.Execute(null);
        Assert.StartsWith("Posted PMT/", main.Entry.Status, StringComparison.Ordinal);
        Assert.Equal(1, books.Trackers.ListLoans().Single(l => l.Id == loan.Id).InstalmentsPaid);
    }

    [Fact]
    public void Cancelling_the_draft_does_not_mark_anything_paid_on_a_later_post()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        Loan loan = books.Trackers.SaveLoan(null, "Home loan", "SBI", Helpers.Rs(3000000), Helpers.Rs(25000), null, Frequency.Monthly,
            new DateOnly(2026, 11, 10), new DateOnly(2046, 10, 10), books.Id("2001"), string.Empty);
        var main = new MainViewModel(books);
        main.SelectedPage = main.Planner;
        main.Planner.SelectedSection = SectionOf(main.Planner, PlannerSection.Loans);
        main.Planner.MakeEntryCommand.Execute(main.Planner.Rows.Single());
        main.SelectedPage = main.Dashboard;

        books.PostPayment("5102", 100);
        main.SelectedPage = main.Entry;
        main.Entry.Load(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 26), "tea",
            DraftLine.Dr(books.Id("5102"), Helpers.Rs(50)), DraftLine.Cr(books.Id("1001"), Helpers.Rs(50))), null);
        main.Entry.AskPostCommand.Execute(null);
        main.Entry.ConfirmPostCommand.Execute(null);
        Assert.Equal(0, books.Trackers.ListLoans().Single(l => l.Id == loan.Id).InstalmentsPaid);
    }
}

public class BudgetsViewModelTests
{
    [Fact]
    public void Setting_a_monthly_budget_shows_spend_against_it_and_flags_the_dashboard()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        books.PostPayment("5102", 4700, "Groceries");
        var vm = new BudgetsViewModel(books);
        vm.FormTarget = vm.Targets.Single(t => t.Label.StartsWith("5102", StringComparison.Ordinal));
        vm.FormMonth = vm.Months.Single(m => m.Value == 11);
        vm.FormAmount = "5,000";
        vm.SaveCommand.Execute(null);
        Assert.False(vm.StatusIsError, vm.Status);

        vm.Month = vm.Months.Single(m => m.Value == 11);
        BudgetRow row = Assert.Single(vm.Rows);
        Assert.Equal(94, row.Percent);
        Assert.Equal(BudgetState.Near, row.State);
        Assert.Equal("1 near the limit.", vm.Summary);

        var dash = new DashboardViewModel(books);
        dash.Refresh();
        Assert.Contains(dash.Attention, a => a.Kind == "Budget");

        vm.FormAmount = "0";
        vm.SaveCommand.Execute(null);
        Assert.Empty(vm.Rows);
    }
}

public class CopyBudgetsTests
{
    [Fact]
    public void Last_years_budgets_are_copied_without_replacing_ones_already_set()
    {
        using Books books = Helpers.NewBooks();
        var last = new FiscalYear(2025);
        var now = new FiscalYear(2026);
        long groceries = books.Accounts.ListAccounts().Single(a => a.Code == "5102").Id;
        books.Budgets.Set(last, groceries, null, null, new Money(100000));
        books.Budgets.Set(last, groceries, null, 4, new Money(10000));
        books.Budgets.Set(now, groceries, null, 4, new Money(20000));
        var vm = new BudgetsViewModel(books);

        vm.CopyLastYearCommand.Execute(null);

        Assert.False(vm.StatusIsError, vm.Status);
        Assert.Contains("Copied 1", vm.Status, StringComparison.Ordinal);
        Assert.Equal(new[] { 100000L, 20000L }, books.Budgets.List(now).Select(b => b.Amount.Paise));
    }
}

public class RunningLoanTests
{
    [Fact]
    public void A_running_loan_can_start_with_emis_already_paid()
    {
        using Books books = Helpers.NewBooks();
        var vm = new PlannerViewModel(books, (_, _) => { });
        vm.SelectedSection = vm.Sections.Single(o => o.Value == PlannerSection.Loans);
        vm.FormName = "Home loan";
        vm.FormSecondAmount = "25,00,000";
        vm.FormAmount = "21,500";
        vm.FormStart = "05/06/2026";
        vm.FormEnd = "05/05/2046";
        vm.FormPaidSoFar = "6";
        vm.SaveCommand.Execute(null);
        Assert.False(vm.StatusIsError, vm.Status);
        PlannerRow row = Assert.Single(vm.Rows);
        Assert.Contains("6 of 240 paid", row.Detail, StringComparison.Ordinal);
        Assert.StartsWith("05/12/2026", row.When, StringComparison.Ordinal);
    }

    [Fact]
    public void A_card_statement_can_be_corrected_and_keeps_what_was_paid()
    {
        using Books books = Helpers.NewBooks();
        CreditCard card = books.Trackers.SaveCard(null, "Visa", 5, 25, null, null, "");
        CardStatement st = books.Trackers.AddStatement(card.Id, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 25), new Money(500000), new Money(25000));
        books.Trackers.PayStatement(st.Id, new Money(100000));
        var vm = new PlannerViewModel(books, (_, _) => { });
        vm.Refresh();
        vm.SelectedSection = PlannerViewModelTests.SectionOf(vm, PlannerSection.Cards);

        vm.EditCommand.Execute(vm.Rows.Single(r => r.Id == st.Id && r.Kind == PlannerViewModel.KindStatement));
        Assert.Equal("Edit card statement", vm.FormTitle);
        vm.FormAmount = "6,000";
        vm.SaveCommand.Execute(null);

        Assert.False(vm.StatusIsError, vm.Status);
        CardStatement saved = Assert.Single(books.Trackers.ListStatements());
        Assert.Equal(new Money(600000), saved.TotalDue);
        Assert.Equal(new Money(100000), saved.Paid);
        Assert.Equal(st.DueDate, saved.DueDate);
    }

    [Fact]
    public void A_reminder_opens_a_draft_and_is_done_only_when_posted()
    {
        using Books books = Helpers.NewBooks();
        books.Trackers.SaveReminder(null, "Property tax", new DateOnly(2026, 12, 1), new Money(250000), "", "");
        VoucherDraft? opened = null;
        Action? onPosted = null;
        var vm = new PlannerViewModel(books, (d, a) => { opened = d; onPosted = a; });
        vm.Refresh();
        vm.SelectedSection = PlannerViewModelTests.SectionOf(vm, PlannerSection.Reminders);

        vm.MakeEntryCommand.Execute(Assert.Single(vm.Rows));
        Assert.NotNull(opened);
        Assert.Equal(new Money(250000), opened!.TotalCredit);
        var entry = new VoucherEntryViewModel(books);
        entry.Load(opened, null);
        Assert.False(books.Trackers.ListReminders().Single().IsDone);

        onPosted!();
        Assert.True(books.Trackers.ListReminders().Single().IsDone);
    }

    [Fact]
    public void The_last_loan_instalment_can_be_undone()
    {
        using Books books = Helpers.NewBooks();
        Loan loan = books.Trackers.SaveLoan(null, "Car", "SBI", new Money(50000000), new Money(1050000), null, Frequency.Monthly, new DateOnly(2026, 11, 5), new DateOnly(2031, 10, 5), null, "");
        books.Trackers.RecordLoanPayment(loan.Id, new DateOnly(2026, 11, 5));
        var vm = new PlannerViewModel(books, (_, _) => { });
        vm.Refresh();
        vm.SelectedSection = PlannerViewModelTests.SectionOf(vm, PlannerSection.Loans);
        Assert.True(Assert.Single(vm.Rows).CanUndo);

        vm.UndoCommand.Execute(vm.Rows[0]);

        Assert.False(Assert.Single(vm.Rows).CanUndo);
        Assert.Equal(0, books.Trackers.ListLoans().Single().InstalmentsPaid);
    }
}
