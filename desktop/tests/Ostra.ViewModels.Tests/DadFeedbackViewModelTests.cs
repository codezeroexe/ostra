using Ostra.Core;
using Ostra.ViewModels;

namespace Ostra.ViewModels.Tests;

public class DeleteCategoryScreenTests
{
    [Fact]
    public void A_category_is_deleted_after_saying_where_its_accounts_go()
    {
        using Books books = Helpers.NewBooks();
        books.PostPayment("5301", 800, "Petrol");
        var vm = new GroupsViewModel(books);
        vm.Refresh();

        vm.Selected = vm.Rows.Single(r => r.Name == "Transport");
        Assert.True(vm.AskDeleteCommand.CanExecute(null));
        vm.AskDeleteCommand.Execute(null);
        Assert.True(vm.IsConfirmingDelete);
        Assert.Equal("Delete Transport?", vm.DeleteTitle);
        Assert.Contains("Its 1 account moves to Expenses", vm.ConfirmDeleteText, StringComparison.Ordinal);

        vm.ConfirmDeleteCommand.Execute(null);
        Assert.False(vm.IsConfirmingDelete);
        Assert.DoesNotContain(vm.Rows, r => r.Name == "Transport");
        Assert.Contains("Deleted the category Transport", vm.Status, StringComparison.Ordinal);
        Assert.Equal("Expenses", books.Accounts.GetGroup(books.Accounts.FindAccountByCode("5301")!.GroupId).Name);
    }

    [Fact]
    public void Keeping_a_category_changes_nothing_and_special_ones_explain_what_changes()
    {
        using Books books = Helpers.NewBooks();
        var vm = new GroupsViewModel(books);
        vm.Refresh();
        int count = vm.Rows.Count;

        vm.Selected = vm.Rows.Single(r => r.Name == "Health");
        vm.AskDeleteCommand.Execute(null);
        vm.CancelDeleteCommand.Execute(null);
        Assert.False(vm.IsConfirmingDelete);
        Assert.Equal(count, vm.Rows.Count);

        vm.Selected = vm.Rows.Single(r => r.Name == "Capital");
        vm.AskDeleteCommand.Execute(null);
        Assert.False(vm.IsConfirmingDelete);
        Assert.True(vm.StatusIsError);
        Assert.Equal(count, vm.Rows.Count);

        vm.Selected = vm.Rows.Single(r => r.Name == "Cash and bank");
        vm.AskDeleteCommand.Execute(null);
        Assert.True(vm.IsConfirmingDelete);
        Assert.Contains("every account in Assets", vm.ConfirmDeleteText, StringComparison.Ordinal);
    }
}

public class GlTemplateScreenTests
{
    [Fact]
    public void Accounts_are_added_from_the_GL_template_after_a_preview()
    {
        using Books books = Helpers.NewBooks();
        var vm = new AccountsViewModel(books);
        vm.Refresh();
        int before = books.Accounts.ListAccounts().Count;
        string path = Path.Combine(Path.GetTempPath(), "ostra-gl-vm-" + Guid.NewGuid().ToString("N") + ".xlsx");

        vm.SaveGlTemplate(path);
        Assert.True(File.Exists(path));
        Assert.False(vm.StatusIsError);

        vm.LoadGlFile(path);
        Assert.True(vm.IsConfirmingGlImport);
        Assert.Equal(Ostra.Core.Services.AccountImport.Suggestions.Count, vm.GlReady);
        Assert.Contains("Housing", vm.GlImportText, StringComparison.Ordinal);
        Assert.Equal(before, books.Accounts.ListAccounts().Count);

        vm.ConfirmGlImportCommand.Execute(null);
        Assert.False(vm.IsConfirmingGlImport);
        Assert.Equal(before + Ostra.Core.Services.AccountImport.Suggestions.Count, books.Accounts.ListAccounts().Count);
        Assert.Contains(vm.Rows, r => r.Code == "5601");

        vm.LoadGlFile(path);
        Assert.Equal(0, vm.GlReady);
        Assert.False(vm.ConfirmGlImportCommand.CanExecute(null));
        vm.CancelGlImportCommand.Execute(null);
        File.Delete(path);
    }
}
