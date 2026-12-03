using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.ViewModels;

namespace Ostra.ViewModels.Tests;

public class ReportsViewModelTests
{
    [Fact]
    public void Trial_balance_row_opens_the_accounts_ledger_and_entry_opens_the_voucher()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        Voucher paid = books.PostPayment("5102", 450, "Market");
        string? opened = null;
        var vm = new ReportsViewModel(books, n => opened = n);
        vm.Refresh();
        Assert.NotNull(vm.Document);
        Assert.Equal("Trial Balance", vm.Document!.Title);
        Assert.Equal("01/04/2026", vm.FromText);
        Assert.Equal("26/11/2026", vm.ToText);

        var groceries = vm.Document.Rows.Single(r => r.Cells[0].Text == "5102");
        vm.Open(groceries);
        Assert.Equal(ReportKind.Ledger, vm.Kind.Value);
        Assert.Equal("5102", vm.Account!.Code);
        Assert.StartsWith("Ledger: 5102", vm.Document!.Title, StringComparison.Ordinal);

        var entry = vm.Document.Rows.Single(r => r.VoucherId is not null);
        vm.Open(entry);
        Assert.Equal(paid.Number, opened);
    }

    [Fact]
    public void Trial_balance_can_include_the_closing_entries()
    {
        using Books books = Helpers.NewBooks(new DateTime(2027, 4, 2));
        books.Fund();
        books.PostPayment("5102", 450);
        books.YearEnd.Close(new FiscalYear(2026));
        var vm = new ReportsViewModel(books, _ => { });
        vm.Refresh();
        vm.LastYearCommand.Execute(null);
        Assert.True(vm.ShowsClosingToggle);
        string Rows() => string.Join("|", vm.Document!.Rows.Select(r => string.Join(",", r.Cells.Select(c => c.Text))));
        string without = Rows();
        vm.ShowClosing = true;
        Assert.NotEqual(without, Rows());
    }

    [Fact]
    public void Bad_dates_clear_the_report_with_a_message()
    {
        using Books books = Helpers.NewBooks();
        var vm = new ReportsViewModel(books, _ => { });
        vm.Refresh();
        vm.FromText = "31/02/2026";
        Assert.Null(vm.Document);
        Assert.True(vm.StatusIsError);
        vm.FromText = "01/04/2025";
        Assert.Null(vm.Document);
        Assert.Contains("one financial year", vm.Status, StringComparison.Ordinal);
        vm.LastYearCommand.Execute(null);
        Assert.NotNull(vm.Document);
    }

    [Fact]
    public void Enquiry_needs_a_ticked_account_and_exports()
    {
        using Books books = Helpers.NewBooks();
        books.Fund();
        books.PostPayment("5102", 450);
        var vm = new ReportsViewModel(books, _ => { });
        vm.Refresh();
        vm.Kind = vm.Kinds.Single(k => k.Value == ReportKind.Enquiry);
        Assert.Null(vm.Document);
        vm.EnquiryAccounts.Single(a => a.Account.Code == "1001").IsSelected = true;
        Assert.NotNull(vm.Document);
        Assert.Equal(2, vm.Document!.Rows.Count);

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        vm.ExportCommand.Execute(path);
        Assert.True(File.Exists(path));
        File.Delete(path);
        Assert.EndsWith(".pdf", vm.SuggestFileName(".pdf"), StringComparison.Ordinal);
        Assert.DoesNotContain("/", vm.SuggestFileName(".pdf"), StringComparison.Ordinal);
    }
}
