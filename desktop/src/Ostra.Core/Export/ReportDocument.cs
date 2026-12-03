using System.Globalization;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.Core.Export;

/// <summary>A cell: text to show, and the amount behind it (rupees) when it is a number, so Excel gets a real number.</summary>
public sealed record ReportCell(string Text, decimal? Number = null)
{
    public static readonly ReportCell Empty = new(string.Empty);

    public static implicit operator ReportCell(string text) => new(text);

    /// <summary>An amount, blank when zero.</summary>
    public static ReportCell Amount(Money m, bool blankZero = true) =>
        m.IsZero && blankZero ? Empty : new ReportCell(m.ToIndianString(), m.Rupees);

    /// <summary>A signed balance shown as an amount with Debit or Credit after it.</summary>
    public static ReportCell Balance(Money signed) =>
        signed.IsZero ? new ReportCell("0.00", 0m) : new ReportCell(Reporting.DrCr(signed), signed.Rupees);
}

public enum RowStyle
{
    Normal,
    Heading,
    Total,
}

/// <summary>A row. <see cref="AccountId"/> or <see cref="VoucherId"/> say what opens when it is clicked.</summary>
public sealed record ReportRow(IReadOnlyList<ReportCell> Cells, RowStyle Style = RowStyle.Normal, long? AccountId = null, long? VoucherId = null);

public sealed record ReportColumn(string Header, bool IsNumber = false, float Width = 1);

/// <summary>A report laid out as a table, ready to export (requirements §8.4): heading, period, generation time, columns and rows.</summary>
public sealed record ReportDocument(string Title, string Period, DateTime Generated, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, string? Note = null)
{
    public string GeneratedText => "Generated " + Generated.ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture);
}

/// <summary>Turns each report into a <see cref="ReportDocument"/>.</summary>
public static class Reporting
{
    public static string Word(Side side) => side == Side.Dr ? "Debit" : "Credit";

    public static string DrCr(Money signed) =>
        signed.IsZero ? "0.00" : signed.Abs().ToIndianString() + (signed.IsNegative ? " Credit" : " Debit");

    public static string Period(DateOnly from, DateOnly to) =>
        $"{DateInput.ToDisplay(from)} to {DateInput.ToDisplay(to)}  (FY {FiscalYear.For(from).Label})";

    public static ReportDocument From(TrialBalance tb, DateTime generated)
    {
        var rows = tb.Rows.Select(r => new ReportRow(new ReportCell[]
        {
            r.Account.Code,
            r.Account.Name,
            r.GroupName,
            ReportCell.Balance(r.Opening),
            ReportCell.Amount(r.Debit),
            ReportCell.Amount(r.Credit),
            r.Closing.IsNegative ? ReportCell.Empty : ReportCell.Amount(r.Closing),
            r.Closing.IsNegative ? ReportCell.Amount(r.Closing.Abs()) : ReportCell.Empty,
        }, AccountId: r.Account.Id)).ToList();
        rows.Add(new ReportRow(new ReportCell[]
        {
            string.Empty, "Total", string.Empty, ReportCell.Empty,
            ReportCell.Amount(tb.TotalDebit, false),
            ReportCell.Amount(tb.TotalCredit, false),
            ReportCell.Amount(tb.ClosingDebit, false),
            ReportCell.Amount(tb.ClosingCredit, false),
        }, RowStyle.Total));
        return new ReportDocument(
            "Trial Balance",
            Period(tb.From, tb.To),
            generated,
            new[] { new ReportColumn("Code", false, 0.6f), new ReportColumn("Account", false, 1.8f), new ReportColumn("Category", false, 1.3f), new ReportColumn("Opening", true, 1.9f), new ReportColumn("Debit", true, 1.1f), new ReportColumn("Credit", true, 1.1f), new ReportColumn("Closing debit", true, 1.2f), new ReportColumn("Closing credit", true, 1.2f) },
            rows,
            tb.Agrees ? null : "The closing debits and credits do not agree.");
    }

    public static ReportDocument From(LedgerExtract x, DateTime generated)
    {
        var rows = new List<ReportRow>
        {
            new(new ReportCell[] { DateInput.ToDisplay(x.From), string.Empty, "Opening balance", ReportCell.Empty, ReportCell.Empty, ReportCell.Balance(x.Opening) }, RowStyle.Heading),
        };
        rows.AddRange(x.Entries.Select(e => new ReportRow(new ReportCell[]
        {
            DateInput.ToDisplay(e.Date), e.Number, e.Narration, ReportCell.Amount(e.Debit), ReportCell.Amount(e.Credit), ReportCell.Balance(e.Running),
        }, VoucherId: e.VoucherId)));
        rows.Add(new ReportRow(new ReportCell[] { DateInput.ToDisplay(x.To), string.Empty, "Total and closing balance", ReportCell.Amount(x.TotalDebit, false), ReportCell.Amount(x.TotalCredit, false), ReportCell.Balance(x.Closing) }, RowStyle.Total));
        return new ReportDocument(
            $"Ledger: {x.Account.Code} {x.Account.Name}",
            Period(x.From, x.To),
            generated,
            new[] { new ReportColumn("Date", false, 0.9f), new ReportColumn("Entry", false, 1.4f), new ReportColumn("Narration", false, 2.2f), new ReportColumn("Debit", true, 1.1f), new ReportColumn("Credit", true, 1.1f), new ReportColumn("Balance", true, 1.8f) },
            rows);
    }

    public static ReportDocument FromEnquiry(IReadOnlyList<LedgerEntry> entries, DateOnly from, DateOnly to, DateTime generated)
    {
        var rows = entries.Select(e => new ReportRow(new ReportCell[]
        {
            DateInput.ToDisplay(e.Date), e.Number, e.Account.Code + " " + e.Account.Name, e.Narration, ReportCell.Amount(e.Debit), ReportCell.Amount(e.Credit),
        }, VoucherId: e.VoucherId)).ToList();
        rows.Add(new ReportRow(new ReportCell[]
        {
            string.Empty, string.Empty, string.Empty, "Total",
            ReportCell.Amount(TrialBalance.Sum(entries.Select(e => e.Debit)), false),
            ReportCell.Amount(TrialBalance.Sum(entries.Select(e => e.Credit)), false),
        }, RowStyle.Total));
        return new ReportDocument(
            "Ledger enquiry",
            $"{DateInput.ToDisplay(from)} to {DateInput.ToDisplay(to)}",
            generated,
            new[] { new ReportColumn("Date", false, 0.9f), new ReportColumn("Entry", false, 1.4f), new ReportColumn("Account", false, 1.6f), new ReportColumn("Narration", false, 2.2f), new ReportColumn("Debit", true, 1.1f), new ReportColumn("Credit", true, 1.1f) },
            rows);
    }

    public static ReportDocument From(IncomeExpenditure ie, DateTime generated)
    {
        var rows = new List<ReportRow>();
        void Section(string title, IReadOnlyList<StatementLine> lines, Money total, Money previous)
        {
            rows.Add(new ReportRow(new ReportCell[] { title, string.Empty, ReportCell.Empty, ReportCell.Empty }, RowStyle.Heading));
            rows.AddRange(lines.Select(l => new ReportRow(new ReportCell[] { l.Account.Code + " " + l.Account.Name, l.GroupName, ReportCell.Amount(l.Amount, false), ReportCell.Amount(l.PreviousAmount) }, AccountId: l.Account.Id)));
            rows.Add(new ReportRow(new ReportCell[] { "Total " + title.ToLowerInvariant(), string.Empty, ReportCell.Amount(total, false), ReportCell.Amount(previous, false) }, RowStyle.Total));
        }

        Section("Income", ie.Income, ie.TotalIncome, ie.PreviousTotalIncome);
        Section("Expenditure", ie.Expenditure, ie.TotalExpenditure, ie.PreviousTotalExpenditure);
        rows.Add(new ReportRow(new ReportCell[]
        {
            ie.Surplus.IsNegative ? "Deficit (expenditure over income)" : "Surplus (income over expenditure)",
            string.Empty,
            ReportCell.Amount(ie.Surplus.Abs(), false),
            ReportCell.Amount(ie.PreviousSurplus.Abs(), false),
        }, RowStyle.Total));
        return new ReportDocument(
            "Income and Expenditure Account",
            Period(ie.From, ie.To),
            generated,
            new[] { new ReportColumn("Account", false, 2.4f), new ReportColumn("Category", false, 1.6f), new ReportColumn("This period", true, 1.2f), new ReportColumn("Same period last year", true, 1.2f) },
            rows);
    }

    public static ReportDocument From(AssetsLiabilities al, DateTime generated)
    {
        var rows = new List<ReportRow>();
        void Section(string title, IEnumerable<StatementLine> lines, Money total, Money previous)
        {
            rows.Add(new ReportRow(new ReportCell[] { title, string.Empty, ReportCell.Empty, ReportCell.Empty }, RowStyle.Heading));
            rows.AddRange(lines.Select(l => new ReportRow(new ReportCell[] { l.Account.Code + " " + l.Account.Name, l.GroupName, ReportCell.Amount(l.Amount, false), ReportCell.Amount(l.PreviousAmount) }, AccountId: l.Account.Id)));
            rows.Add(new ReportRow(new ReportCell[] { "Total " + title.ToLowerInvariant(), string.Empty, ReportCell.Amount(total, false), ReportCell.Amount(previous, false) }, RowStyle.Total));
        }

        Money prevAssets = TrialBalance.Sum(al.Assets.Select(l => l.PreviousAmount));
        Money prevLiabilities = TrialBalance.Sum(al.Liabilities.Select(l => l.PreviousAmount));
        Section("Assets", al.Assets, al.TotalAssets, prevAssets);
        Section("Liabilities", al.Liabilities, al.TotalLiabilities, prevLiabilities);
        rows.Add(new ReportRow(new ReportCell[] { "Net worth", string.Empty, ReportCell.Empty, ReportCell.Empty }, RowStyle.Heading));
        rows.AddRange(al.Capital.Select(l => new ReportRow(new ReportCell[] { l.Account.Code + " " + l.Account.Name, l.GroupName, ReportCell.Amount(l.Amount, false), ReportCell.Amount(l.PreviousAmount) }, AccountId: l.Account.Id)));
        if (!al.SurplusToDate.IsZero)
        {
            rows.Add(new ReportRow(new ReportCell[] { al.SurplusToDate.IsNegative ? "Deficit for the year so far" : "Surplus for the year so far", "Income less expenditure", ReportCell.Amount(al.SurplusToDate, false), ReportCell.Empty }));
        }

        rows.Add(new ReportRow(new ReportCell[] { "Net worth (assets less liabilities)", string.Empty, ReportCell.Amount(al.NetWorth, false), ReportCell.Amount(prevAssets - prevLiabilities, false) }, RowStyle.Total));
        return new ReportDocument(
            "Personal Assets and Liabilities Statement",
            $"As at {DateInput.ToDisplay(al.AsOf)}  (FY {FiscalYear.For(al.AsOf).Label})",
            generated,
            new[] { new ReportColumn("Account", false, 2.4f), new ReportColumn("Category", false, 1.6f), new ReportColumn("Amount", true, 1.2f), new ReportColumn("A year earlier", true, 1.2f) },
            rows,
            al.Agrees ? null : "Assets do not equal liabilities plus net worth.");
    }
}
