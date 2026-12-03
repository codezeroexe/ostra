using ClosedXML.Excel;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.Core.Tests;

public sealed class ExcelImportTests : IDisposable
{
    private readonly Books _books = TestBooks.Create();
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ostra-import-{Guid.NewGuid():N}.xlsx");
    private string _groceries;
    private string _fuel;
    private string _cash;

    public ExcelImportTests()
    {
        var accounts = _books.Accounts.ListAccounts().Where(a => a.IsActive && !a.IsSystem).ToList();
        _cash = "1001";
        _groceries = accounts.First(a => a.Code.StartsWith('5')).Code;
        _fuel = accounts.Last(a => a.Code.StartsWith('5')).Code;
        _books.Import.WriteTemplate(_path);
    }

    public void Dispose()
    {
        _books.Dispose();
        File.Delete(_path);
    }

    private ImportPreview Preview(params object[][] rows)
    {
        using (var book = new XLWorkbook(_path))
        {
            IXLWorksheet sheet = book.Worksheet(1);
            sheet.Range("A2:H100").Clear(XLClearOptions.Contents);
            for (int r = 0; r < rows.Length; r++)
            {
                for (int c = 0; c < rows[r].Length; c++)
                {
                    sheet.Cell(r + 2, c + 1).Value = XLCellValue.FromObject(rows[r][c]);
                }
            }

            book.Save();
        }

        using FileStream stream = File.OpenRead(_path);
        return _books.Import.Preview(stream);
    }

    private object[] Row(object date, object amount, string narration, string reference = "", string? account = null, string type = "Money out") =>
        new[] { date, type, account ?? _groceries, _cash, amount, "Cash", reference, narration };

    [Fact]
    public void Template_with_no_rows_previews_as_empty()
    {
        using FileStream stream = File.OpenRead(_path);
        ImportPreview preview = _books.Import.Preview(stream);
        Assert.Empty(preview.Rows);
        Assert.Empty(preview.Entries);
    }

    [Fact]
    public void Rows_with_the_same_date_narration_and_reference_become_one_entry()
    {
        ImportPreview preview = Preview(
            Row("08/11/2026", 820, "Market", "M-4"),
            Row(new DateTime(2026, 11, 8), "260.00", "Market", "M-4", account: _fuel));

        Assert.Equal("Ready, one entry with row 3", preview.Rows[0].Result);
        Assert.Equal(1, _books.Import.Post(preview));
        Voucher v = Assert.Single(_books.Vouchers.List(new VoucherFilter()));
        Assert.Equal(108_000, v.TotalDebit.Paise);
        Assert.Equal(3, v.Lines.Count);
        VoucherLine paid = Assert.Single(v.Lines, l => !l.Credit.IsZero);
        Assert.Equal(PaymentMode.Cash, paid.PaymentMode);
        Assert.Equal("M-4", paid.Reference);
    }

    [Fact]
    public void Money_in_credits_the_income_account_and_debits_where_it_went()
    {
        string income = _books.Accounts.ListAccounts().First(a => a.Code.StartsWith('4')).Code;
        _books.Import.Post(Preview(Row("05/11/2026", 62000, "Salary", account: income, type: "Money in")));

        Voucher v = Assert.Single(_books.Vouchers.List(new VoucherFilter()));
        Assert.Equal(VoucherType.RCT, v.Type);
        Assert.Equal(_books.Id(_cash), Assert.Single(v.Lines, l => !l.Debit.IsZero).AccountId);
    }

    [Fact]
    public void Bad_rows_are_explained_and_left_out()
    {
        _books.Accounts.SetActive(_books.Id(_fuel), false);
        ImportPreview preview = Preview(
            Row("02/11/2026", 100, "Good"),
            Row("07/11/2026", 500, "Auto", account: "5999"),
            Row("31/11/2026", 150, "Milk"),
            Row("02/11/2026", 10, "Off", account: _fuel),
            Row("02/11/2026", 10.005, "Paise"),
            Row("02/11/2026", 0, "Zero"));

        Assert.Equal("Account code 5999 does not exist", preview.Rows[1].Result);
        Assert.Equal("31/11/2026 is not a date", preview.Rows[2].Result);
        Assert.Equal($"Account {_fuel} is switched off", preview.Rows[3].Result);
        Assert.Equal(5, preview.Errors);
        Assert.Equal(1, _books.Import.Post(preview));
        Assert.Single(_books.Vouchers.List(new VoucherFilter()));
    }

    [Fact]
    public void Importing_the_same_file_twice_posts_nothing_the_second_time()
    {
        object[][] rows = { Row("02/11/2026", 100, "Tea"), Row("02/11/2026", 100, "Tea") };
        ImportPreview first = Preview(rows);
        Assert.Equal(1, _books.Import.Post(first));
        Assert.Equal(20_000, _books.Vouchers.List(new VoucherFilter())[0].TotalDebit.Paise);

        ImportPreview again = Preview(rows);
        Assert.Equal(2, again.Imported);
        Assert.Empty(again.Entries);
        Assert.Equal(0, _books.Import.Post(first));
        Assert.Single(_books.Vouchers.List(new VoucherFilter()));
    }

    [Fact]
    public void Fixing_a_bad_row_and_importing_again_posts_only_that_row()
    {
        _books.Import.Post(Preview(Row("08/11/2026", 820, "Market", "M-4"), Row("08/11/2026", 260, "Market", "M-4", account: "5999")));

        ImportPreview fixedUp = Preview(Row("08/11/2026", 820, "Market", "M-4"), Row("08/11/2026", 260, "Market", "M-4", account: _fuel));
        Assert.Equal(1, fixedUp.Imported);
        Assert.Equal(1, _books.Import.Post(fixedUp));
        Assert.Equal(108_000, _books.Vouchers.List(new VoucherFilter()).Sum(v => v.TotalDebit.Paise));
    }

    [Fact]
    public void A_failure_part_way_posts_nothing()
    {
        ImportPreview preview = Preview(Row("02/11/2026", 100, "One"), Row("03/11/2026", 200, "Two", account: _fuel));
        _books.Accounts.SetActive(_books.Id(_fuel), false);

        Assert.Throws<VoucherValidationException>(() => _books.Import.Post(preview));
        Assert.Empty(_books.Vouchers.List(new VoucherFilter()));

        _books.Accounts.SetActive(_books.Id(_fuel), true);
        Assert.Equal(2, _books.Import.Post(preview));
    }

    [Fact]
    public void A_missing_column_or_a_file_that_is_not_excel_is_refused()
    {
        using (var book = new XLWorkbook(_path))
        {
            book.Worksheet(1).Cell("E1").Value = "Rupees";
            book.Save();
        }

        using (FileStream stream = File.OpenRead(_path))
        {
            Assert.Contains("Amount", Assert.Throws<MasterDataException>(() => _books.Import.Preview(stream)).Message);
        }

        Assert.Throws<MasterDataException>(() => _books.Import.Preview(new MemoryStream(new byte[] { 1, 2, 3 })));
    }
}
