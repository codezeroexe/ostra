using Varavu.Core;
using Varavu.Core.Data;
using Varavu.Core.Domain;
using Varavu.Core.Services;
using Varavu.ViewModels;

namespace Varavu.ViewModels.Tests;

public class ViewModelTests
{
    private static Books NewBooks() => Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));

    private static AccountOption Acc(VoucherEntryViewModel vm, string code) => vm.Accounts.Single(a => a.Code == code);

    [Fact]
    public void Entry_enables_post_only_when_balanced_and_posts_once()
    {
        using Books books = NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Narration = "Vegetables";
        vm.Lines[0].Account = Acc(vm, "5102");
        vm.Lines[0].DebitText = "450";
        vm.Lines[1].Account = Acc(vm, "1001");
        vm.Lines[1].CreditText = "400";

        Assert.False(vm.AskPostCommand.CanExecute(null));
        Assert.Contains("₹50.00", vm.DifferenceText, StringComparison.Ordinal);

        vm.Lines[1].CreditText = "450";
        Assert.True(vm.AskPostCommand.CanExecute(null));
        vm.AskPostCommand.Execute(null);
        Assert.True(vm.IsConfirming);
        vm.ConfirmPostCommand.Execute(null);

        Assert.Equal("Posted PMT/2026-27/00001.", vm.Status);
        Assert.Single(books.Vouchers.List(new VoucherFilter()));
        Assert.Equal(2, vm.Lines.Count);
        Assert.True(vm.Lines.All(l => l.IsBlank));
    }

    [Fact]
    public void Entry_reports_bad_dates_and_amounts()
    {
        using Books books = NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.DateText = "31/02/2026";
        vm.Lines[0].Account = Acc(vm, "5102");
        vm.Lines[0].DebitText = "10";
        vm.Lines[1].Account = Acc(vm, "1001");
        vm.Lines[1].CreditText = "10";
        vm.AskPostCommand.Execute(null);
        Assert.False(vm.IsConfirming);
        Assert.Contains(vm.Errors, e => e.StartsWith("Date", StringComparison.Ordinal));

        vm.Lines[1].CreditText = "ten";
        Assert.False(vm.IsBalanced);
    }

    [Fact]
    public void Balance_fills_the_remaining_amount()
    {
        using Books books = NewBooks();
        var vm = new VoucherEntryViewModel(books);
        vm.Refresh();
        vm.Lines[0].DebitText = "1,250.50";
        vm.BalanceCommand.Execute(vm.Lines[1]);
        Assert.Equal("1,250.50", vm.Lines[1].CreditText);
    }

    [Fact]
    public void Edit_from_list_voids_original_and_posts_replacement()
    {
        using Books books = NewBooks();
        var main = new MainViewModel(books);
        Voucher v = books.Vouchers.Post(VoucherDraft.New(
            VoucherType.PMT, new DateOnly(2026, 11, 26), "Veg",
            DraftLine.Dr(books.Accounts.FindAccountByCode("5102")!.Id, Money.FromRupees(450)),
            DraftLine.Cr(books.Accounts.FindAccountByCode("1001")!.Id, Money.FromRupees(450))));

        main.SelectedPage = main.VoucherList;
        main.VoucherList.Selected = main.VoucherList.Rows.Single();
        main.VoucherList.EditCommand.Execute(null);
        Assert.Same(main.Entry, main.SelectedPage);
        Assert.True(main.Entry.IsAmending);

        main.Entry.Lines[0].DebitText = "540";
        main.Entry.Lines[1].CreditText = "540";
        main.Entry.AskPostCommand.Execute(null);
        Assert.False(main.Entry.IsConfirming); // reason missing
        main.Entry.AmendReason = "Typo";
        main.Entry.AskPostCommand.Execute(null);
        main.Entry.ConfirmPostCommand.Execute(null);

        Assert.Equal(VoucherStatus.Void, books.Vouchers.Get(v.Id).Status);
        Assert.Contains("PMT/2026-27/00002", main.Entry.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void Void_from_list_needs_reason_and_confirmation()
    {
        using Books books = NewBooks();
        var list = new VoucherListViewModel(books, (_, _) => { });
        Voucher v = books.Vouchers.Post(VoucherDraft.New(
            VoucherType.PMT, new DateOnly(2026, 11, 26), "Veg",
            DraftLine.Dr(books.Accounts.FindAccountByCode("5102")!.Id, Money.FromRupees(1)),
            DraftLine.Cr(books.Accounts.FindAccountByCode("1001")!.Id, Money.FromRupees(1))));
        list.Refresh();
        list.Selected = list.Rows.Single();
        list.AskVoidCommand.Execute(null);
        Assert.True(list.StatusIsError);
        list.VoidReason = "Duplicate";
        list.AskVoidCommand.Execute(null);
        Assert.True(list.IsConfirmingVoid);
        list.ConfirmVoidCommand.Execute(null);
        Assert.Equal(VoucherStatus.Void, books.Vouchers.Get(v.Id).Status);
        Assert.Empty(list.Rows);
        list.IncludeVoid = true;
        Assert.Single(list.Rows);
    }

    [Fact]
    public void Accounts_page_blocks_deleting_used_account()
    {
        using Books books = NewBooks();
        var vm = new AccountsViewModel(books);
        vm.Refresh();
        books.Openings.Set(books.Accounts.FindAccountByCode("1001")!.Id, new FiscalYear(2026), Money.FromRupees(10), Side.Dr);
        vm.Selected = vm.Rows.Single(r => r.Code == "1001");
        vm.AskDeleteCommand.Execute(null);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.IsConfirmingDelete);

        vm.Selected = vm.Rows.Single(r => r.Code == "5901");
        vm.AskDeleteCommand.Execute(null);
        Assert.True(vm.IsConfirmingDelete);
        vm.ConfirmDeleteCommand.Execute(null);
        Assert.DoesNotContain(vm.Rows, r => r.Code == "5901");
    }

    [Fact]
    public void Opening_balance_row_saves_and_shows_capital_difference()
    {
        using Books books = NewBooks();
        var vm = new OpeningBalancesViewModel(books);
        vm.Refresh();
        OpeningRowViewModel cash = vm.Rows.Single(r => r.Code == "1001");
        cash.AmountText = "5,000";
        Assert.True(cash.IsDirty);
        cash.SaveCommand.Execute(null);
        Assert.False(cash.IsDirty);
        Assert.Contains("OPN/2026-27/00001", vm.VoucherInfo, StringComparison.Ordinal);
        Assert.Contains("₹5,000.00 Cr", vm.Totals, StringComparison.Ordinal);
    }
}
