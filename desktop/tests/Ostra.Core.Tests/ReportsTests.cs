using Ostra.Core.Domain;
using Ostra.Core.Export;
using Ostra.Core.Services;
using static Ostra.Core.Tests.TestBooks;

namespace Ostra.Core.Tests;

public class ReportsTests
{
    private static readonly FiscalYear Fy = new(2026);

    /// <summary>Openings: cash 5,000, bank 2,45,000, home loan 1,80,000 Cr (capital takes the rest). Then three entries.</summary>
    private static Books Sample()
    {
        Books books = Create();
        books.Openings.Set(books.Id("1001"), Fy, Rs(5000), Side.Dr);
        books.Openings.Set(books.Id("1101"), Fy, Rs(245000), Side.Dr);
        books.Openings.Set(books.Id("2001"), Fy, Rs(180000), Side.Cr);
        books.Openings.Post(Fy);
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 5, 1), "Pension May",
            DraftLine.Dr(books.Id("1101"), Rs(42000), PaymentMode.Bank), DraftLine.Cr(books.Id("4002"), Rs(42000))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 6, 10), "Market and power",
            DraftLine.Dr(books.Id("5102"), Rs(450)), DraftLine.Dr(books.Id("5201"), Rs(1830)),
            DraftLine.Cr(books.Id("1001"), Rs(450), PaymentMode.Cash), DraftLine.Cr(books.Id("1101"), Rs(1830), PaymentMode.Upi)));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 7, 5), "Refund of power overcharge",
            DraftLine.Dr(books.Id("1101"), Rs(200), PaymentMode.Bank), DraftLine.Cr(books.Id("5201"), Rs(200))));
        return books;
    }

    [Fact]
    public void Trial_balance_shows_opening_movement_and_closing_and_agrees()
    {
        using Books books = Sample();
        TrialBalance tb = books.Reports.TrialBalance(Fy.Start, Fy.End);
        TrialBalanceRow bank = tb.Rows.Single(r => r.Account.Code == "1101");
        Assert.Equal(Rs(245000), bank.Opening);
        Assert.Equal(Rs(42200), bank.Debit);
        Assert.Equal(Rs(1830), bank.Credit);
        Assert.Equal(Rs(285370), bank.Closing);
        Assert.Equal(Rs(-70000), tb.Rows.Single(r => r.Account.Code == "3001").Closing);
        Assert.True(tb.Agrees);
        Assert.DoesNotContain(tb.Rows, r => r.Account.Code == "5901");
    }

    [Fact]
    public void Trial_balance_for_a_later_period_carries_earlier_entries_into_opening()
    {
        using Books books = Sample();
        TrialBalance tb = books.Reports.TrialBalance(new DateOnly(2026, 6, 1), Fy.End);
        TrialBalanceRow bank = tb.Rows.Single(r => r.Account.Code == "1101");
        Assert.Equal(Rs(287000), bank.Opening);
        Assert.Equal(Rs(200), bank.Debit);
        Assert.Equal(Rs(-42000), tb.Rows.Single(r => r.Account.Code == "4002").Opening);
        Assert.True(tb.Agrees);
    }

    [Fact]
    public void Void_vouchers_drop_out_of_reports()
    {
        using Books books = Sample();
        Voucher v = books.Vouchers.List(new VoucherFilter(Text: "Market")).Single();
        books.Vouchers.Void(v.Id, "Entered twice");
        TrialBalance tb = books.Reports.TrialBalance(Fy.Start, Fy.End);
        Assert.DoesNotContain(tb.Rows, r => r.Account.Code == "5102");
        Assert.Equal(Rs(5000), tb.Rows.Single(r => r.Account.Code == "1001").Closing);
    }

    [Fact]
    public void Period_must_be_inside_one_year()
    {
        using Books books = Sample();
        Assert.Throws<MasterDataException>(() => books.Reports.TrialBalance(new DateOnly(2026, 3, 1), new DateOnly(2026, 5, 1)));
        Assert.Throws<MasterDataException>(() => books.Reports.TrialBalance(new DateOnly(2026, 6, 1), new DateOnly(2026, 5, 1)));
    }

    [Fact]
    public void Ledger_extract_has_running_balance_on_the_accounts_side()
    {
        using Books books = Sample();
        LedgerExtract x = books.Reports.Extract(books.Id("1101"), Fy.Start, Fy.End);
        Assert.Equal(Rs(245000), x.Opening);
        Assert.Equal(new[] { Rs(287000), Rs(285170), Rs(285370) }, x.Entries.Select(e => e.Running));
        Assert.Equal(Rs(285370), x.Closing);
        Assert.Equal("2,85,370.00 Debit", Reporting.DrCr(x.Closing));

        LedgerExtract loan = books.Reports.Extract(books.Id("2001"), Fy.Start, Fy.End);
        Assert.Equal("1,80,000.00 Credit", Reporting.DrCr(loan.Closing));
    }

    [Fact]
    public void Ledger_extract_filter_keeps_the_closing_true()
    {
        using Books books = Sample();
        LedgerExtract x = books.Reports.Extract(books.Id("1101"), Fy.Start, Fy.End, "refund");
        LedgerEntry only = Assert.Single(x.Entries);
        Assert.Equal(Rs(285370), only.Running);
        Assert.Equal(Rs(285370), x.Closing);
    }

    [Fact]
    public void Income_and_expenditure_nets_refunds_and_shows_surplus()
    {
        using Books books = Sample();
        IncomeExpenditure ie = books.Reports.IncomeAndExpenditure(Fy.Start, Fy.End);
        Assert.Equal(Rs(42000), ie.TotalIncome);
        Assert.Equal(Rs(1630), ParseLine(ie, "5201"));
        Assert.Equal(Rs(2080), ie.TotalExpenditure);
        Assert.Equal(Rs(39920), ie.Surplus);
    }

    private static Money ParseLine(IncomeExpenditure ie, string code) => ie.Expenditure.Single(l => l.Account.Code == code).Amount;

    [Fact]
    public void Assets_and_liabilities_agree_with_surplus_in_net_worth()
    {
        using Books books = Sample();
        AssetsLiabilities al = books.Reports.AssetsAndLiabilities(new DateOnly(2026, 11, 26));
        Assert.Equal(Rs(4550 + 285370), al.TotalAssets);
        Assert.Equal(Rs(180000), al.TotalLiabilities);
        Assert.Equal(Rs(39920), al.SurplusToDate);
        Assert.Equal(Rs(70000 + 39920), al.NetWorth);
        Assert.True(al.Agrees);
    }

    [Fact]
    public void Enquiry_lists_entries_for_several_accounts()
    {
        using Books books = Sample();
        var entries = books.Reports.Enquiry(new[] { books.Id("1001"), books.Id("5201") }, Fy.Start, Fy.End);
        Assert.Equal(3, entries.Count);
        Assert.All(entries, e => Assert.Contains(e.Account.Code, new[] { "1001", "5201" }));
    }

    [Fact]
    public void Exports_every_report_to_excel_and_pdf()
    {
        using Books books = Sample();
        var generated = new DateTime(2026, 11, 26, 15, 30, 0);
        var docs = new[]
        {
            Reporting.From(books.Reports.TrialBalance(Fy.Start, Fy.End), generated),
            Reporting.From(books.Reports.Extract(books.Id("1101"), Fy.Start, Fy.End), generated),
            Reporting.From(books.Reports.IncomeAndExpenditure(Fy.Start, Fy.End), generated),
            Reporting.From(books.Reports.AssetsAndLiabilities(new DateOnly(2026, 11, 26)), generated),
            Reporting.FromEnquiry(books.Reports.Enquiry(new[] { books.Id("1001") }, Fy.Start, Fy.End), Fy.Start, Fy.End, generated),
        };
        string dir = Directory.CreateTempSubdirectory("ostra-export").FullName;
        try
        {
            foreach (ReportDocument doc in docs)
            {
                string name = Path.Combine(dir, doc.Title.Split(':')[0].Replace(' ', '-'));
                Exporters.ToExcel(doc, name + ".xlsx");
                Exporters.ToPdf(doc, name + ".pdf");
                Assert.True(new FileInfo(name + ".xlsx").Length > 1000);
                byte[] pdf = File.ReadAllBytes(name + ".pdf");
                Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
            }

            using var book = new ClosedXML.Excel.XLWorkbook(Path.Combine(dir, "Trial-Balance.xlsx"));
            var ws = book.Worksheet(1);
            Assert.Equal("Trial Balance", ws.Cell(1, 1).GetString());
            Assert.Equal("Code", ws.Cell(5, 1).GetString());
            Assert.Equal(5000m, ws.Cell(6, 4).GetValue<decimal>());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
