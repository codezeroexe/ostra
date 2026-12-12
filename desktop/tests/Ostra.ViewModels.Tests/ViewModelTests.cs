using Ostra.Core;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using Ostra.ViewModels;

namespace Ostra.ViewModels.Tests;

internal static class Helpers
{
    public static readonly DateTime Nov26 = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

    public static Books NewBooks(DateTime? now = null) => Books.OpenInMemory(new FixedClock(now ?? Nov26));

    public static long Id(this Books b, string code) => b.Accounts.FindAccountByCode(code)!.Id;

    public static Money Rs(decimal r) => Money.FromRupees(r);

    public static AccountOption Acc(this VoucherEntryViewModel vm, string code) => vm.Accounts.Single(a => a.Code == code);

    /// <summary>Opens ₹1,00,000 each in cash and bank so payments don't trip the negative-cash warning.</summary>
    public static void Fund(this Books b)
    {
        b.Openings.Set(b.Id("1001"), new FiscalYear(2026), Rs(100000), Side.Dr);
        b.Openings.Set(b.Id("1101"), new FiscalYear(2026), Rs(100000), Side.Dr);
        b.Openings.Post(new FiscalYear(2026));
    }

    public static Voucher PostPayment(this Books b, string expense, decimal amount, string narration = "x", DateOnly? date = null) =>
        b.Vouchers.Post(VoucherDraft.New(
            VoucherType.PMT, date ?? new DateOnly(2026, 11, 26), narration,
            DraftLine.Dr(b.Id(expense), Rs(amount)), DraftLine.Cr(b.Id("1001"), Rs(amount))));
}

public class VoucherEntryTests
{
    [Fact]
    public void Quick_payment_posts_with_the_money_account_credited()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();

        Assert.True(vm.IsQuick);
        Assert.Equal("1001", vm.MoneyAccount!.Code);
        Assert.Equal("Paid from", vm.MoneyAccountLabel);
        Assert.NotEmpty(vm.PostBlockedReason);
        Assert.False(vm.AskPostCommand.CanExecute(null));

        vm.Narration = "Vegetables";
        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].AmountText = "450";
        vm.Lines[1].Account = vm.Acc("5201");
        vm.Lines[1].AmountText = "1,200";
        Assert.Empty(vm.PostBlockedReason);
        Assert.Equal("₹1,650.00", vm.TotalDebitText);

        vm.AskPostCommand.Execute(null);
        Assert.True(vm.IsConfirming);
        vm.ConfirmPostCommand.Execute(null);

        Assert.Equal("Posted PMT/2026-27/00001.", vm.Status);
        Voucher v = Assert.Single(books.Vouchers.List(new VoucherFilter(Type: VoucherType.PMT)));
        Assert.Equal(3, v.Lines.Count);
        Assert.Equal(Helpers.Rs(1650), v.Lines.Single(l => l.AccountId == books.Id("1001")).Credit);
        Assert.Equal(Helpers.Rs(450), v.Lines.Single(l => l.AccountId == books.Id("5102")).Debit);
    }

    [Fact]
    public void Quick_receipt_debits_the_money_account()
    {
        using Books books = Helpers.NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Type = vm.Types.Single(t => t.Value == VoucherType.RCT);
        Assert.Equal("Received into", vm.MoneyAccountLabel);
        vm.MoneyAccount = vm.Acc("1101");
        vm.Lines[0].Account = vm.Acc("4002");
        vm.Lines[0].AmountText = "42000";
        vm.AskPostCommand.Execute(null);
        vm.ConfirmPostCommand.Execute(null);
        Voucher v = Assert.Single(books.Vouchers.List(new VoucherFilter(Type: VoucherType.RCT)));
        Assert.Equal(Helpers.Rs(42000), v.Lines.Single(l => l.AccountId == books.Id("1101")).Debit);
    }

    [Fact]
    public void Journal_uses_the_full_grid_and_says_why_it_cannot_post()
    {
        using Books books = Helpers.NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Type = vm.Types.Single(t => t.Value == VoucherType.JNL);
        Assert.True(vm.IsFull);

        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].DebitText = "450";
        vm.Lines[1].Account = vm.Acc("1001");
        vm.Lines[1].CreditText = "400";
        Assert.False(vm.AskPostCommand.CanExecute(null));
        Assert.Equal("Debits and credits differ by ₹50.00.", vm.PostBlockedReason);
        Assert.Contains("₹50.00", vm.DifferenceText, StringComparison.Ordinal);

        vm.FillDifferenceCommand.Execute(vm.Lines[1]);
        Assert.Equal("450.00", vm.Lines[1].CreditText);
        Assert.Empty(vm.PostBlockedReason);
        Assert.True(vm.AskPostCommand.CanExecute(null));
    }

    // F6
    [Fact]
    public void A_mistyped_amount_is_flagged_at_the_cell_and_Post_always_says_why_it_is_disabled()
    {
        using Books books = Helpers.NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Type = vm.Types.Single(t => t.Value == VoucherType.JNL);
        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].DebitText = "45O";
        vm.Lines[1].Account = vm.Acc("1001");
        vm.Lines[1].CreditText = "450";

        Assert.True(vm.Lines[0].HasDebitError);
        Assert.Contains("\"45O\" is not an amount", vm.Lines[0].DebitError, StringComparison.Ordinal);
        Assert.False(vm.Lines[1].HasCreditError);
        Assert.False(vm.AskPostCommand.CanExecute(null));
        Assert.StartsWith("Line 1:", vm.PostBlockedReason, StringComparison.Ordinal);
        Assert.Contains("45O", vm.PostBlockedReason, StringComparison.Ordinal);

        vm.Lines[0].DebitText = "450";
        Assert.False(vm.Lines[0].HasDebitError);
        Assert.Empty(vm.PostBlockedReason);
    }

    [Theory]
    [InlineData("4,5,0")]
    [InlineData("-5")]
    public void Odd_amounts_are_flagged(string typed)
    {
        using Books books = Helpers.NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].AmountText = typed;
        Assert.True(vm.Lines[0].HasAmountError);
        Assert.NotEmpty(vm.PostBlockedReason);
    }

    // F5, F9
    [Fact]
    public void Typo_dates_are_flagged_and_the_date_is_kept_for_the_next_voucher()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();

        vm.DateText = "5";
        vm.NormalizeDate();
        Assert.Equal("05/11/2026", vm.DateText);
        vm.DateText = "5/11";
        vm.NormalizeDate();
        Assert.Equal("05/11/2026", vm.DateText);

        vm.DateText = "25/11/62";
        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].AmountText = "10";
        vm.AskPostCommand.Execute(null);

        // An old year is allowed now, but the confirmation names the year so a typo is caught.
        Assert.True(vm.IsConfirming);
        Assert.Contains(vm.Warnings, w => w.Contains("1962-63", StringComparison.Ordinal));
        vm.CancelPostCommand.Execute(null);

        vm.DateText = "25/11/2029";
        vm.AskPostCommand.Execute(null);
        Assert.False(vm.IsConfirming);
        Assert.Contains(vm.Errors, e => e.Contains("Check the year", StringComparison.Ordinal));

        vm.DateText = "15/04/27";
        vm.AskPostCommand.Execute(null);
        Assert.True(vm.IsConfirming);
        Assert.Contains(vm.Warnings, w => w.Contains("2027-28", StringComparison.Ordinal));
        Assert.Equal("Post anyway", vm.ConfirmButtonText);
        vm.CancelPostCommand.Execute(null);
        Assert.DoesNotContain(books.Vouchers.List(new VoucherFilter()), v => v.Type == VoucherType.PMT);

        vm.DateText = "05/11/2026";
        vm.AskPostCommand.Execute(null);
        Assert.Empty(vm.Warnings);
        Assert.Equal("Yes, post", vm.ConfirmButtonText);
        vm.ConfirmPostCommand.Execute(null);
        Assert.Equal("05/11/2026", vm.DateText);
    }

    [Fact]
    public void A_bad_date_blocks_posting_with_a_reason()
    {
        using Books books = Helpers.NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.DateText = "31/02/2026";
        Assert.NotNull(vm.DateError);
        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].AmountText = "10";
        Assert.StartsWith("Date:", vm.PostBlockedReason, StringComparison.Ordinal);
    }

    // F13, F14
    [Fact]
    public void Soft_warnings_are_listed_in_the_confirmation_but_do_not_block()
    {
        using Books books = Helpers.NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].AmountText = "50000";
        vm.AskPostCommand.Execute(null);
        Assert.Contains(vm.Warnings, w => w.Contains("would go into credit", StringComparison.Ordinal));
        vm.ConfirmPostCommand.Execute(null);
        Assert.Single(books.Vouchers.List(new VoucherFilter(Type: VoucherType.PMT)));
    }

    [Fact]
    public void Switching_to_the_full_grid_keeps_what_was_typed()
    {
        using Books books = Helpers.NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].AmountText = "450";
        vm.UseFullGrid = true;

        Assert.True(vm.IsFull);
        EntryLineViewModel l1 = vm.Lines.Single(l => l.Account?.Code == "5102");
        EntryLineViewModel l2 = vm.Lines.Single(l => l.Account?.Code == "1001");
        Assert.Equal("450.00", l1.DebitText);
        Assert.Equal("450.00", l2.CreditText);
        Assert.Empty(vm.PostBlockedReason);

        vm.UseFullGrid = false;
        Assert.True(vm.IsQuick);
        Assert.Equal("450.00", vm.Lines.Single(l => l.Account?.Code == "5102").AmountText);
        Assert.Equal("1001", vm.MoneyAccount!.Code);
    }

    [Fact]
    public void A_voucher_with_two_money_lines_opens_in_the_full_grid_when_edited()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        Voucher v = books.Vouchers.Post(VoucherDraft.New(
            VoucherType.PMT, new DateOnly(2026, 11, 22), "Market and bill",
            DraftLine.Dr(books.Id("5102"), Helpers.Rs(450)),
            DraftLine.Dr(books.Id("5201"), Helpers.Rs(1830)),
            DraftLine.Cr(books.Id("1001"), Helpers.Rs(450), PaymentMode.Cash),
            DraftLine.Cr(books.Id("1101"), Helpers.Rs(1830), PaymentMode.Upi)));

        var vm = new VoucherEntryViewModel(books);
        vm.Load(books.Vouchers.ToDraft(v.Id), v.Id);
        Assert.True(vm.IsFull);
        Assert.Equal(4, vm.Lines.Count(l => !l.IsBlank));

        VoucherDraft simple = books.Vouchers.ToDraft(books.PostPayment("5102", 10).Id);
        vm.Load(simple, null);
        Assert.True(vm.IsQuick);
        Assert.Equal("1001", vm.MoneyAccount!.Code);
    }

    // F8
    [Theory]
    [InlineData("groc", true)]
    [InlineData("Gro", true)]
    [InlineData("G", true)]
    [InlineData("5102", true)]
    [InlineData("51", true)]
    [InlineData("rocer", false)]
    [InlineData("savings acc", true)]
    [InlineData("bank", true)]
    [InlineData("", true)]
    public void Account_picker_matches_code_or_any_word_in_the_name(string typed, bool expected)
    {
        bool groceries = AccountOption.Matches(typed, new AccountOption(1, "5102", "Groceries", true));
        bool savings = AccountOption.Matches(typed, new AccountOption(2, "1101", "Savings bank account", true));
        Assert.Equal(expected, typed is "savings acc" or "bank" ? savings : groceries);
    }

    [Fact]
    public void Picker_shows_the_accounts_current_balance()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Lines[0].Account = vm.Acc("1001");
        Assert.Equal("Balance ₹1,00,000.00", vm.Lines[0].BalanceText);
        vm.Lines[1].Account = vm.Acc("5102");
        Assert.Equal("Balance ₹0.00", vm.Lines[1].BalanceText);
    }

    [Fact]
    public void Edit_from_list_voids_original_and_posts_replacement_and_links_both_ways()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        var main = new MainViewModel(books);
        Voucher v = books.PostPayment("5102", 450, "Veg");

        main.SelectedPage = main.VoucherList;
        main.VoucherList.Selected = main.VoucherList.Rows.Single(r => r.Number == v.Number);
        main.VoucherList.EditCommand.Execute(null);
        Assert.Same(main.Entry, main.SelectedPage);
        Assert.True(main.Entry.IsAmending);

        main.Entry.Lines[0].AmountText = "540";
        main.Entry.AskPostCommand.Execute(null);
        Assert.False(main.Entry.IsConfirming); // reason missing
        main.Entry.AmendReason = "Typo";
        main.Entry.AskPostCommand.Execute(null);
        main.Entry.ConfirmPostCommand.Execute(null);

        Assert.Equal(VoucherStatus.Void, books.Vouchers.Get(v.Id).Status);
        Assert.Contains("PMT/2026-27/00002", main.Entry.Status, StringComparison.Ordinal);

        // Replaced-by and replaces links in the register.
        var list = main.VoucherList;
        list.IncludeVoid = true;
        list.Selected = list.Rows.Single(r => r.Number == "PMT/2026-27/00001");
        Assert.Equal("PMT/2026-27/00002", list.ReplacedByNumber);
        list.ShowReplacedByCommand.Execute(null);
        Assert.Equal("PMT/2026-27/00002", list.Selected!.Number);
        Assert.Equal("PMT/2026-27/00001", list.ReplacesNumber);
    }
}

public class RegisterTests
{
    [Fact]
    public void Deleting_an_entry_asks_first_and_the_reason_is_optional()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        var list = new VoucherListViewModel(books, (_, _) => { });
        Voucher v = books.PostPayment("5102", 50000);
        Voucher w = books.PostPayment("5102", 100);
        list.Refresh();
        list.Selected = list.Rows.Single(r => r.Number == v.Number);
        list.AskVoidCommand.Execute(null);
        Assert.True(list.IsConfirmingVoid);
        Assert.Equal("PMT/2026-27/00001 (₹50,000.00) is taken out of the list, balances and reports. Turn on Show deleted to see it again.", list.ConfirmVoidText);

        // No reason needed.
        list.ConfirmVoidCommand.Execute(null);
        Assert.False(list.IsConfirmingVoid);
        Assert.Equal(VoucherStatus.Void, books.Vouchers.Get(v.Id).Status);
        Assert.Equal("Deleted", books.Vouchers.Get(v.Id).VoidReason);
        Assert.DoesNotContain(list.Rows, r => r.Number == v.Number);

        // A reason given is kept.
        list.Selected = list.Rows.Single(r => r.Number == w.Number);
        list.AskVoidCommand.Execute(null);
        list.VoidReason = "Duplicate";
        list.ConfirmVoidCommand.Execute(null);
        Assert.Equal("Duplicate", books.Vouchers.Get(w.Id).VoidReason);

        list.IncludeVoid = true;
        Assert.Contains(list.Rows, r => r.Number == v.Number);
    }

    // F12
    [Fact]
    public void Register_searches_amount_account_and_short_number_and_filters_by_type_and_date()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        books.PostPayment("5102", 450, string.Empty, new DateOnly(2026, 11, 5));
        books.PostPayment("5201", 1830, "Electricity bill", new DateOnly(2026, 11, 22));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 1), "Pension",
            DraftLine.Dr(books.Id("1101"), Helpers.Rs(42000)), DraftLine.Cr(books.Id("4002"), Helpers.Rs(42000))));

        var list = new VoucherListViewModel(books, (_, _) => { });
        list.Refresh();
        Assert.Equal(4, list.Rows.Count); // opening + 3

        VoucherRow blank = list.Rows.Single(r => r.Date == "05/11/2026");
        Assert.Equal(string.Empty, blank.Narration);
        Assert.Equal("Cash in hand → Groceries", blank.Particulars);
        Assert.Equal("Money out", blank.Type);

        list.Search = "450";
        Assert.Equal("05/11/2026", list.Rows.Single().Date);
        list.Search = "electricity";
        Assert.Equal("22/11/2026", list.Rows.Single().Date);
        list.Search = "pmt/2026-27/1";
        Assert.Equal("05/11/2026", list.Rows.Single().Date);
        list.Search = string.Empty;

        list.TypeFilter = list.TypeFilters.Single(t => t.Value == VoucherType.RCT);
        Assert.Equal("Pension", list.Rows.Single().Narration);
        list.TypeFilter = list.TypeFilters[0];
        list.FromText = "2/11";
        list.ToText = "10/11/2026";
        Assert.Equal("05/11/2026", list.Rows.Single().Date);
        Assert.Equal(new DateTime(2026, 11, 10), list.ToDate);
        list.ToDate = new DateTime(2026, 11, 12);
        Assert.Equal("12/11/2026", list.ToText);
        list.ClearDatesCommand.Execute(null);
        Assert.False(list.HasDateFilter);
        list.FromText = "2/11";
        list.ToText = "10/11/2026";
        list.ToText = "xx";
        Assert.True(list.StatusIsError);
    }
}

public class AccountsAndGroupsTests
{
    [Fact]
    public void Adding_an_account_follows_the_group_with_a_suggested_code_and_side()
    {
        using Books books = Helpers.NewBooks();
        var vm = new AccountsViewModel(books);
        vm.Refresh();
        vm.Group = vm.Groups.Single(g => g.Label.StartsWith("Household", StringComparison.Ordinal));
        Assert.Equal("5103", vm.Code);
        Assert.Equal(Side.Dr, vm.Side!.Value);
        Assert.False(vm.HasCodeWarning);

        vm.Name = "Milk";
        vm.AddCommand.Execute(null);
        Assert.Contains(vm.Rows, r => r.Code == "5103" && r.Name == "Milk");

        vm.NewCommand.Execute(null);
        vm.Code = "9999";
        Assert.True(vm.HasCodeWarning);
        Assert.Contains("usually start with 5", vm.CodeWarning, StringComparison.Ordinal);
    }

    [Fact]
    public void Deactivating_an_account_with_a_balance_asks_first_and_deleting_a_used_one_is_blocked()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        var vm = new AccountsViewModel(books);
        vm.Refresh();

        vm.Selected = vm.Rows.Single(r => r.Code == "1001");
        vm.ToggleActiveCommand.Execute(null);
        Assert.True(vm.IsConfirmingDeactivate);
        Assert.Contains("₹1,00,000.00", vm.ConfirmDeactivateText, StringComparison.Ordinal);
        vm.CancelDeactivateCommand.Execute(null);
        Assert.True(books.Accounts.GetAccount(books.Id("1001")).IsActive);
        vm.ToggleActiveCommand.Execute(null);
        vm.ConfirmDeactivateCommand.Execute(null);
        Assert.False(books.Accounts.GetAccount(books.Id("1001")).IsActive);
        Assert.Equal("Inactive", vm.Rows.Single(r => r.Code == "1001").State);

        vm.AskDeleteCommand.Execute(null);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.IsConfirmingDelete);

        vm.Selected = vm.Rows.Single(r => r.Code == "5901");
        vm.ToggleActiveCommand.Execute(null); // zero balance: no question
        Assert.False(vm.IsConfirmingDeactivate);
        vm.Selected = vm.Rows.Single(r => r.Code == "5901");
        Assert.Equal("Activate", vm.ToggleActiveText);
        vm.AskDeleteCommand.Execute(null);
        Assert.True(vm.IsConfirmingDelete);
        vm.ConfirmDeleteCommand.Execute(null);
        Assert.DoesNotContain(vm.Rows, r => r.Code == "5901");
    }

    [Fact]
    public void Moving_an_account_with_history_to_another_nature_is_refused_with_an_explanation()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        books.PostPayment("5102", 10);
        var vm = new AccountsViewModel(books);
        vm.Refresh();
        vm.Selected = vm.Rows.Single(r => r.Code == "5102");
        vm.Group = vm.Groups.Single(g => g.Label.StartsWith("Investments", StringComparison.Ordinal));
        vm.SaveCommand.Execute(null);
        Assert.True(vm.StatusIsError);
        Assert.Contains("past figures", vm.Status, StringComparison.Ordinal);
    }

    // F17
    [Fact]
    public void Groups_screen_adds_a_sub_group_and_renames_it()
    {
        using Books books = Helpers.NewBooks();
        var vm = new GroupsViewModel(books);
        vm.Refresh();
        Assert.Contains(vm.Rows, r => r.Name == "Cash and bank");

        vm.Parent = vm.Parents.Single(p => p.Label.TrimStart() == "Cash and bank");
        Assert.True(vm.NatureIsFixed);
        vm.Name = "Bank accounts";
        vm.AddCommand.Execute(null);
        GroupRow added = vm.Rows.Single(r => r.Name == "Bank accounts");
        Assert.Equal("asset", added.Nature);
        Assert.StartsWith("    ", added.Display, StringComparison.Ordinal);

        vm.Selected = added;
        vm.Name = "Banks";
        vm.RenameCommand.Execute(null);
        Assert.Contains(vm.Rows, r => r.Name == "Banks");

        vm.Parent = vm.Parents[0];
        vm.Nature = vm.Natures.Single(n => n.Value == GroupNature.Expense);
        vm.Name = "Taxes";
        vm.AddCommand.Execute(null);
        Assert.Equal("expense", vm.Rows.Single(r => r.Name == "Taxes").Nature);
    }
}

public class OpeningBalancesPageTests
{
    private static OpeningRowViewModel Row(OpeningBalancesViewModel vm, string code) => vm.Groups.SelectMany(g => g.Rows).Single(r => r.Code == code);

    // F2, F16
    [Fact]
    public void Lists_balance_sheet_accounts_in_groups_and_posts_one_voucher_after_confirmation()
    {
        using Books books = Helpers.NewBooks();
        var vm = new OpeningBalancesViewModel(books);
        vm.Refresh();

        Assert.DoesNotContain(vm.Groups.SelectMany(g => g.Rows), r => r.Code is "4001" or "5102");
        Assert.DoesNotContain(vm.Groups.SelectMany(g => g.Rows), r => r.Code == "3001");
        Assert.Contains(vm.Groups, g => g.Title == "Assets: Cash and bank");
        Assert.False(vm.AskPostCommand.CanExecute(null));

        Row(vm, "1001").AmountText = "5,000";
        Row(vm, "1101").AmountText = "2,00,000";
        OpeningRowViewModel loan = Row(vm, "2001");
        loan.AmountText = "1,50,000";
        Assert.Equal("You have ₹2,05,000.00", vm.Groups.Single(g => g.Title == "Assets: Cash and bank").Subtotal);
        Assert.Equal("₹2,05,000.00", vm.DebitTotal);
        Assert.Equal("₹1,50,000.00", vm.CreditTotal);
        Assert.Equal("₹55,000.00", vm.NetWorth);
        Assert.True(vm.AskPostCommand.CanExecute(null));
        Assert.Empty(books.Vouchers.List(new VoucherFilter(IncludeVoid: true)));

        vm.AskPostCommand.Execute(null);
        Assert.True(vm.IsConfirming);
        Assert.Contains("net worth ₹55,000.00", vm.ConfirmText, StringComparison.Ordinal);
        Assert.Empty(books.Vouchers.List(new VoucherFilter(IncludeVoid: true)));

        vm.ConfirmPostCommand.Execute(null);
        Voucher v = Assert.Single(books.Vouchers.List(new VoucherFilter(IncludeVoid: true)));
        Assert.Equal("OPN/2026-27/00001", v.Number);
        Assert.Contains("OPN/2026-27/00001", vm.VoucherInfo, StringComparison.Ordinal);
        Assert.False(vm.AskPostCommand.CanExecute(null));
    }

    [Fact]
    public void A_bad_amount_is_flagged_on_its_row_and_stops_the_post()
    {
        using Books books = Helpers.NewBooks();
        var vm = new OpeningBalancesViewModel(books);
        vm.Refresh();
        OpeningRowViewModel cash = Row(vm, "1001");
        cash.AmountText = "5O00";
        Assert.True(cash.HasAmountError);
        vm.AskPostCommand.Execute(null);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.IsConfirming);
    }

    // F1
    [Fact]
    public void An_inactive_account_with_a_balance_stays_on_the_screen_and_does_not_block_changes()
    {
        using Books books = Helpers.NewBooks();
        var vm = new OpeningBalancesViewModel(books);
        vm.Refresh();
        Row(vm, "1001").AmountText = "5000";
        Row(vm, "1202").AmountText = "3,20,000";
        vm.AskPostCommand.Execute(null);
        vm.ConfirmPostCommand.Execute(null);

        books.Accounts.SetActive(books.Id("1202"), false);
        vm.Refresh();
        OpeningRowViewModel mf = Row(vm, "1202");
        Assert.Equal("Mutual funds (inactive)", mf.Name);
        Assert.Equal("3,20,000.00", mf.AmountText);

        Row(vm, "1001").AmountText = "6000";
        vm.AskPostCommand.Execute(null);
        Assert.True(vm.IsConfirming, vm.Status);
        vm.ConfirmPostCommand.Execute(null);
        Assert.Contains("OPN/2026-27/00002", vm.VoucherInfo, StringComparison.Ordinal);
        Assert.Contains("₹3,26,000.00", vm.Totals, StringComparison.Ordinal);
    }

    // F3
    [Fact]
    public void Books_begin_date_moves_the_opening_and_brings_in_year_to_date_income_and_expense()
    {
        using Books books = Helpers.NewBooks();
        var vm = new OpeningBalancesViewModel(books);
        vm.Refresh();
        Assert.Equal("Starting balances as on 01/04/2026", vm.Heading);

        vm.BooksBeginText = "26/11/2026";
        vm.SetBooksBeginCommand.Execute(null);
        Assert.Equal("Starting balances as on 26/11/2026", vm.Heading);
        Assert.Contains(vm.Groups, g => g.Title.StartsWith("Expenses: Household", StringComparison.Ordinal) && g.Title.Contains("since 01/04/2026", StringComparison.Ordinal));

        Row(vm, "1101").AmountText = "1,00,000";
        Row(vm, "5102").AmountText = "12,000";
        vm.AskPostCommand.Execute(null);
        vm.ConfirmPostCommand.Execute(null);
        Voucher v = Assert.Single(books.Vouchers.List(new VoucherFilter()));
        Assert.Equal(new DateOnly(2026, 11, 26), v.Date);

        vm.BooksBeginText = "xx";
        vm.SetBooksBeginCommand.Execute(null);
        Assert.True(vm.StatusIsError);
    }
}

public class DashboardTests
{
    [Fact]
    public void Many_cash_and_bank_accounts_including_subgroup_ones_are_listed_and_folded_after_six()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        long cashBankGroup = books.Accounts.FindAccountByCode("1001")!.GroupId;
        AccountGroup wallets = books.Accounts.CreateGroup("Wallets", GroupNature.Asset, cashBankGroup);
        long income = books.Accounts.FindAccountByCode("4002")!.Id;
        for (int i = 1; i <= 6; i++)
        {
            long group = i % 2 == 0 ? wallets.Id : cashBankGroup;
            Account acc = books.Accounts.CreateAccount("11" + (10 + i), "Account " + i, group);
            books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 3), "Top up " + i,
                DraftLine.Dr(acc.Id, Money.FromRupees(100 * i), PaymentMode.Bank), DraftLine.Cr(income, Money.FromRupees(100 * i))));
        }

        var vm = new DashboardViewModel(books);
        vm.Refresh();
        Assert.Equal(8, vm.CashAndBank.Count);
        Assert.Contains(vm.CashAndBank, r => r.Name == "Account 2" && r.Group == "Wallets");
        Assert.Equal(6, vm.ShownCash.Count);
        Assert.True(vm.HasMoreCash);
        Assert.Equal("Show all 8 accounts", vm.CashToggleText);
        vm.ToggleCashCommand.Execute(null);
        Assert.Equal(8, vm.ShownCash.Count);
        Assert.Equal("Show fewer", vm.CashToggleText);
    }

    // F4 stopgap
    [Fact]
    public void After_1_April_the_dashboard_still_shows_last_years_closing_balances()
    {
        var clock = new FixedClock(Helpers.Nov26);
        using Books books = Books.OpenInMemory(clock);
        books.Fund();
        clock.UtcNow = new DateTime(2027, 4, 2, 10, 0, 0, DateTimeKind.Utc);

        var vm = new DashboardViewModel(books);
        vm.Refresh();
        Assert.Contains("Nothing posted in 2027-28 yet", vm.Summary, StringComparison.Ordinal);
        Assert.Contains("closing position of 2026-27", vm.Summary, StringComparison.Ordinal);
        Assert.Contains(vm.CashAndBank, r => r.Name == "Cash in hand" && r.Balance == "₹1,00,000.00 Debit");
        Assert.Equal("Cash and bank  ·  2 accounts", vm.CashHeading);
        Assert.False(vm.HasMoreCash);
    }
}

public class DashboardFiguresTests
{
    [Fact]
    public void Empty_books_show_the_empty_state()
    {
        using Books books = Helpers.NewBooks();
        var vm = new DashboardViewModel(books);
        vm.Refresh();
        Assert.False(vm.HasData);
        Assert.True(vm.IsEmpty);
        Assert.Empty(vm.Kpis);
    }

    [Fact]
    public void Figures_cover_cash_income_expense_and_surplus()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        long Id(string code) => books.Accounts.FindAccountByCode(code)!.Id;
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 1), "Pension",
            DraftLine.Dr(Id("1001"), Money.FromRupees(42000), PaymentMode.Cash), DraftLine.Cr(Id("4002"), Money.FromRupees(42000))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 5), "Groceries",
            DraftLine.Dr(Id("5102"), Money.FromRupees(450)), DraftLine.Cr(Id("1001"), Money.FromRupees(450), PaymentMode.Cash)));

        var vm = new DashboardViewModel(books);
        vm.Refresh();
        Assert.True(vm.HasData);
        Assert.Equal("FY 2026-27", vm.ShownYear);
        Assert.Equal("₹42,000.00", vm.Kpis.Single(k => k.Label == "Income").Value);
        Assert.Equal("₹450.00", vm.Kpis.Single(k => k.Label == "Expenses").Value);
        Assert.Equal("₹41,550.00", vm.Kpis.Single(k => k.Label == "Surplus").Value);
        Assert.Equal(12, vm.Months.Count);
        Assert.Equal("Apr", vm.Months[0].Label);
        Assert.Equal(42000m, vm.Months.Single(m => m.Label == "Nov").Income);
        Assert.Equal("Groceries", Assert.Single(vm.TopExpenses).Name);
    }
}

public class VoucherSignTests
{
    [Fact]
    public void Receipts_show_plus_payments_show_minus_and_others_no_sign()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        long Id(string code) => books.Accounts.FindAccountByCode(code)!.Id;
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 1), "Pension",
            DraftLine.Dr(Id("1001"), Money.FromRupees(500), PaymentMode.Cash), DraftLine.Cr(Id("4002"), Money.FromRupees(500))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 2), "Groceries",
            DraftLine.Dr(Id("5102"), Money.FromRupees(450)), DraftLine.Cr(Id("1001"), Money.FromRupees(450), PaymentMode.Cash)));

        var vm = new VoucherListViewModel(books, (_, _) => { });
        vm.Refresh();
        VoucherRow receipt = vm.Rows.Single(r => r.Narration == "Pension");
        VoucherRow payment = vm.Rows.Single(r => r.Narration == "Groceries");
        VoucherRow opening = vm.Rows.First(r => r.IsSystem);
        Assert.Equal("+₹500.00", receipt.Signed);
        Assert.True(receipt.IsIn);
        Assert.Equal("\u2212₹450.00", payment.Signed);
        Assert.True(payment.IsOut);
        Assert.Equal(opening.Amount, opening.Signed);
        // Helpers.Nov26 is 10:00 UTC, so 3:30 PM in India.
        Assert.Equal("03:30 PM", receipt.Time);
        Assert.Equal("Cash", receipt.Method);
        Assert.Equal("Cash", payment.Method);
        Assert.Equal(string.Empty, opening.Method);
        vm.Selected = receipt;
        Assert.Contains("(recorded 26/11/2026 03:30 PM)", vm.SelectedDetail, StringComparison.Ordinal);
    }
}

public class ShellTests
{
    [Fact]
    public void Sidebar_can_be_hidden_and_shown()
    {
        using Books books = Helpers.NewBooks();
        var main = new MainViewModel(books);
        Assert.True(main.IsSidebarOpen);
        main.ToggleSidebarCommand.Execute(null);
        Assert.False(main.IsSidebarOpen);
        Assert.True(main.IsSidebarHidden);
        main.ToggleSidebarCommand.Execute(null);
        Assert.True(main.IsSidebarOpen);
    }

    [Fact]
    public void Picking_a_year_in_the_sidebar_moves_the_pages_to_it()
    {
        using Books books = Helpers.NewBooks();
        var main = new MainViewModel(books);
        FiscalYear now = main.SelectedYear;
        main.SelectedPage = main.Budgets;

        main.SelectedYear = now.Previous;
        Assert.Equal(now.Previous, main.Budgets.Year);
        Assert.Equal(DateInput.ToDisplay(now.Previous.Start), main.VoucherList.FromText);
        Assert.Equal(DateInput.ToDisplay(now.Previous.End), main.Reports.ToText);

        main.SelectedYear = now;
        Assert.Equal(string.Empty, main.VoucherList.FromText);
        Assert.Equal(now, main.Budgets.Year);

        main.Budgets.Year = now.Next;
        Assert.Equal(now.Next, main.SelectedYear);
    }

    [Fact]
    public void New_voucher_is_a_dialog_over_the_current_page()
    {
        using Books books = Helpers.NewBooks();
        var main = new MainViewModel(books);
        Assert.DoesNotContain(main.Entry, main.NavPages);
        main.SelectedPage = main.Accounts;

        main.NewVoucherCommand.Execute(null);
        Assert.True(main.IsEntryOpen);
        Assert.Same(main.Accounts, main.ContentPage);
        Assert.Same(main.Accounts, main.BookSelection);

        main.CloseEntryCommand.Execute(null);
        Assert.False(main.IsEntryOpen);
        Assert.Same(main.Accounts, main.SelectedPage);
    }

    [Fact]
    public void Choosing_a_page_in_the_sidebar_closes_the_dialog()
    {
        using Books books = Helpers.NewBooks();
        var main = new MainViewModel(books);
        main.NewVoucherCommand.Execute(null);
        main.NavSelection = main.Backup;
        Assert.False(main.IsEntryOpen);
        Assert.Same(main.Backup, main.ContentPage);
    }

    [Fact]
    public void Palette_filters_moves_and_runs()
    {
        using Books books = Helpers.NewBooks();
        var main = new MainViewModel(books);
        bool dark = main.IsDark;

        main.Palette.Open();
        Assert.True(main.Palette.IsOpen);
        Assert.Contains(main.Palette.Items, c => c.Title == "New entry");

        main.Palette.Query = "go backup";
        Assert.Equal("Go to Backup and restore", Assert.Single(main.Palette.Items).Title);
        main.Palette.RunSelected();
        Assert.False(main.Palette.IsOpen);
        Assert.Same(main.Backup, main.SelectedPage);

        main.Palette.Open();
        main.Palette.Query = "dark";
        main.Palette.RunSelected();
        Assert.NotEqual(dark, main.IsDark);

        main.Palette.Open();
        main.Palette.Move(1);
        Assert.Equal(main.Palette.Items[1], main.Palette.Selected);
        main.Palette.Move(-5);
        Assert.Equal(main.Palette.Items[0], main.Palette.Selected);
    }
}

public class Round2ViewModelTests
{
    [Fact]
    public void Posting_raises_Posted_so_the_view_can_refocus()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        int raised = 0;
        vm.Posted += (_, _) => raised++;
        vm.Lines[0].Account = vm.Acc("5102");
        vm.Lines[0].AmountText = "10";
        vm.AskPostCommand.Execute(null);
        vm.ConfirmPostCommand.Execute(null);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Opening_totals_follow_what_is_typed()
    {
        using Books books = Helpers.NewBooks();
        var vm = new OpeningBalancesViewModel(books);
        vm.Refresh();
        OpeningRowViewModel cash = vm.Groups.SelectMany(g => g.Rows).Single(r => r.Code == "1001");
        cash.AmountText = "12,500";
        Assert.Contains("You have ₹12,500.00", vm.Totals, StringComparison.Ordinal);
        Assert.Contains("Net worth ₹12,500.00", vm.Totals, StringComparison.Ordinal);
    }

    [Fact]
    public void Year_end_screen_previews_then_closes_and_reopens()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        books.PostPayment("5102", 450, string.Empty, new DateOnly(2026, 11, 5));
        ((FixedClock)books.Clock).UtcNow = new DateTime(2027, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        var vm = new YearEndViewModel(books);
        Assert.Equal("2026-27", vm.YearLabel);
        vm.Refresh();
        Assert.True(vm.CanClose);
        Assert.Contains("Deficit", vm.ResultText, StringComparison.Ordinal);
        Assert.NotEmpty(vm.CarryForward);

        vm.AskCloseCommand.Execute(null);
        Assert.True(vm.IsConfirming);
        vm.ConfirmActionCommand.Execute(null);
        Assert.True(books.Years.Find(new FiscalYear(2026))!.IsClosed);
        Assert.True(vm.IsClosed);
        Assert.False(vm.StatusIsError);

        vm.AskReopenCommand.Execute(null);
        Assert.True(vm.StatusIsError);
        vm.ReopenReason = "Missed a bill";
        vm.AskReopenCommand.Execute(null);
        Assert.Equal("Yes, reopen", vm.ConfirmButtonText);
        vm.ConfirmActionCommand.Execute(null);
        Assert.False(books.Years.Find(new FiscalYear(2026))!.IsClosed);
    }

    [Fact]
    public void Backup_asks_before_replacing_and_restore_needs_a_valid_file()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-vm-" + Guid.NewGuid().ToString("N"));
        try
        {
            string live = Path.Combine(dir, "live.db");
            Books books = Books.Open(live, new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));
            var vm = new BackupViewModel(books, live, Path.Combine(dir, "backups"), () => new DateTime(2026, 11, 26, 12, 0, 0));
            Assert.EndsWith("ostra-2026-11-26.db", vm.BackupPath, StringComparison.Ordinal);
            vm.BackUpCommand.Execute(null);
            Assert.True(File.Exists(vm.BackupPath));
            string saved = vm.BackupPath;

            vm.BackUpCommand.Execute(null);
            Assert.True(vm.IsConfirming);
            vm.CancelConfirmCommand.Execute(null);

            vm.RestorePath = Path.Combine(dir, "missing.db");
            vm.AskRestoreCommand.Execute(null);
            Assert.True(vm.StatusIsError);
            Assert.False(vm.IsConfirming);

            vm.RestorePath = saved;
            vm.AskRestoreCommand.Execute(null);
            Assert.True(vm.IsConfirming);
            vm.ConfirmActionCommand.Execute(null);
            Assert.True(vm.NeedsRestart);
            Assert.Contains("Close Ostra", vm.Status, StringComparison.Ordinal);
            Assert.Single(Directory.GetFiles(dir, "ostra-before-restore-*.db"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Closed_year_is_flagged_as_soon_as_the_date_is_typed_and_register_explains_why_edit_is_off()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        books.PostPayment("5102", 450, string.Empty, new DateOnly(2026, 11, 5));
        ((FixedClock)books.Clock).UtcNow = new DateTime(2027, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        books.YearEnd.Close(new FiscalYear(2026));

        var entry = new VoucherEntryViewModel(books);
        entry.Refresh();
        entry.DateText = "05/11/2026";
        Assert.Contains("is closed", entry.DateError, StringComparison.Ordinal);
        entry.Lines[0].Account = entry.Acc("5102");
        entry.Lines[0].AmountText = "10";
        Assert.Contains("is closed", entry.PostBlockedReason, StringComparison.Ordinal);
        Assert.False(entry.AskPostCommand.CanExecute(null));

        var list = new VoucherListViewModel(books, (_, _) => { });
        list.Refresh();
        list.Selected = list.Rows.First(r => r.Type == "Money out");
        Assert.False(list.EditCommand.CanExecute(null));
        Assert.False(list.AskVoidCommand.CanExecute(null));
        Assert.Contains("closed", list.ChangeBlockedReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Reopen_confirmation_warns_about_next_year_entries_and_dashboard_reminds()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        books.PostPayment("5102", 450, string.Empty, new DateOnly(2026, 11, 5));
        ((FixedClock)books.Clock).UtcNow = new DateTime(2027, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        books.YearEnd.Close(new FiscalYear(2026));
        books.PostPayment("5102", 300, string.Empty, new DateOnly(2027, 4, 3));

        var vm = new YearEndViewModel(books);
        vm.Refresh();
        vm.ReopenReason = "Fix March";
        vm.AskReopenCommand.Execute(null);
        Assert.Contains("already has 1 entry", vm.ConfirmText, StringComparison.Ordinal);
        vm.ConfirmActionCommand.Execute(null);

        var dash = new DashboardViewModel(books);
        dash.Refresh();
        Assert.True(dash.HasNotice);
        Assert.Contains("2026-27", dash.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void Backup_refuses_the_live_file_and_a_failed_restore_asks_for_a_restart()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-vm2-" + Guid.NewGuid().ToString("N"));
        try
        {
            string live = Path.Combine(dir, "live.db");
            Books books = Books.Open(live);
            var vm = new BackupViewModel(books, live, Path.Combine(dir, "b"));
            vm.RestorePath = live;
            vm.AskRestoreCommand.Execute(null);
            Assert.True(vm.StatusIsError);
            Assert.False(vm.IsConfirming);
            Assert.False(vm.NeedsRestart);
            Assert.Contains("using now", vm.Status, StringComparison.Ordinal);

            vm.BackupPath = live;
            vm.BackUpCommand.Execute(null);
            vm.ConfirmActionCommand.Execute(null);
            Assert.True(vm.StatusIsError);
            Assert.Contains("using now", vm.Status, StringComparison.Ordinal);
            books.Dispose();
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Reopen_is_refused_at_the_first_click_when_the_later_year_is_closed()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        books.PostPayment("5102", 450, string.Empty, new DateOnly(2026, 11, 5));
        ((FixedClock)books.Clock).UtcNow = new DateTime(2027, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        books.YearEnd.Close(new FiscalYear(2026));
        ((FixedClock)books.Clock).UtcNow = new DateTime(2028, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        books.YearEnd.Close(new FiscalYear(2027));

        var vm = new YearEndViewModel(books) { YearLabel = "2026-27" };
        vm.Refresh();
        Assert.True(vm.IsClosed);
        Assert.False(vm.AskReopenCommand.CanExecute(null));
        Assert.Contains("Reopen 2027-28 first", vm.BlockedReason, StringComparison.Ordinal);
        Assert.False(vm.IsConfirming);
    }
}
