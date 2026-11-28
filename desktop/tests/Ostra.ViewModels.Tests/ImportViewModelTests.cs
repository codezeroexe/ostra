using ClosedXML.Excel;
using Ostra.Core;
using Ostra.Core.Data;

namespace Ostra.ViewModels.Tests;

public sealed class ImportViewModelTests : IDisposable
{
    private readonly Books _books = Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ostra-import-vm-{Guid.NewGuid():N}.xlsx");

    public void Dispose()
    {
        _books.Dispose();
        File.Delete(_path);
    }

    [Fact]
    public void Preview_post_and_preview_again()
    {
        var main = new MainViewModel(_books);
        main.SelectedPage = main.VoucherList;
        main.OpenImportCommand.Execute(null);
        ImportViewModel vm = main.Import;
        Assert.Same(vm, main.ContentPage);
        Assert.Same(main.VoucherList, main.NavSelection);

        vm.SaveTemplate(_path);
        using (var book = new XLWorkbook(_path))
        {
            string expense = _books.Accounts.ListAccounts().First(a => a.Code.StartsWith('5')).Code;
            object[] row = { "02/11/2026", "Money out", expense, "1001", 100, "Cash", "", "Tea" };
            for (int c = 0; c < row.Length; c++)
            {
                book.Worksheet(1).Cell(2, c + 1).Value = XLCellValue.FromObject(row[c]);
            }

            book.Save();
        }

        Assert.False(vm.PostCommand.CanExecute(null));
        vm.Load(_path);
        Assert.Equal("Post 1 entry", vm.PostText);
        vm.PostCommand.Execute(null);

        Assert.Equal("Posted 1 entry.", vm.Status);
        Assert.False(vm.PostCommand.CanExecute(null));
        Assert.True(vm.HasImported);

        vm.BackCommand.Execute(null);
        Assert.Same(main.VoucherList, main.ContentPage);
        Assert.False(vm.HasFile);
    }

    [Fact]
    public void A_file_that_cannot_be_read_says_why()
    {
        var vm = new ImportViewModel(_books, () => { });
        File.WriteAllText(_path, "not a workbook");
        vm.Load(_path);
        Assert.True(vm.StatusIsError);
        Assert.False(vm.HasFile);
    }
}
