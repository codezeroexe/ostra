using Varavu.Core.Domain;

namespace Varavu.Core.Tests;

public class MoneyTests
{
    [Theory]
    [InlineData("1250", 125000)]
    [InlineData("1,250.5", 125050)]
    [InlineData("₹ 1,25,000.00", 12500000)]
    [InlineData("Rs. 40", 4000)]
    [InlineData("0.01", 1)]
    public void Parses_typed_amounts(string text, long paise)
    {
        Assert.True(Money.TryParse(text, out Money m));
        Assert.Equal(paise, m.Paise);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.005")]
    [InlineData("1e5")]
    public void Rejects_bad_amounts(string text) => Assert.False(Money.TryParse(text, out _));

    [Theory]
    [InlineData(0, "₹0.00")]
    [InlineData(12550, "₹125.50")]
    [InlineData(123456750, "₹12,34,567.50")]
    [InlineData(1000000000, "₹1,00,00,000.00")]
    [InlineData(-4500, "-₹45.00")]
    public void Formats_with_indian_grouping(long paise, string expected) =>
        Assert.Equal(expected, new Money(paise).ToDisplayString());

    [Fact]
    public void FromRupees_rejects_fractions_of_a_paisa() =>
        Assert.Throws<ArgumentException>(() => Money.FromRupees(1.005m));
}

public class FiscalYearTests
{
    [Theory]
    [InlineData(2026, 4, 1, "2026-27")]
    [InlineData(2027, 3, 31, "2026-27")]
    [InlineData(2026, 3, 31, "2025-26")]
    [InlineData(1999, 12, 1, "1999-00")]
    public void Year_runs_april_to_march(int y, int m, int d, string label) =>
        Assert.Equal(label, FiscalYear.For(new DateOnly(y, m, d)).Label);

    [Fact]
    public void Label_round_trips()
    {
        Assert.True(FiscalYear.TryParseLabel("2026-27", out FiscalYear fy));
        Assert.Equal(new DateOnly(2026, 4, 1), fy.Start);
        Assert.Equal(new DateOnly(2027, 3, 31), fy.End);
        Assert.False(FiscalYear.TryParseLabel("2026-28", out _));
    }
}

public class DateInputTests
{
    [Theory]
    [InlineData("25/11/2026")]
    [InlineData("25-11-2026")]
    [InlineData("25.11.2026")]
    [InlineData("25/11/26")]
    [InlineData("2026-11-25")]
    [InlineData("5/1/2026", 2026, 1, 5)]
    public void Accepts_day_first_formats(string text, int y = 2026, int m = 11, int d = 25)
    {
        Assert.True(DateInput.TryParse(text, out DateOnly date));
        Assert.Equal(new DateOnly(y, m, d), date);
    }

    [Theory]
    [InlineData("31/02/2026")]
    [InlineData("11/25/2026")]
    [InlineData("tomorrow")]
    public void Rejects_invalid_dates(string text) => Assert.False(DateInput.TryParse(text, out _));

    [Fact]
    public void Displays_dd_mm_yyyy() => Assert.Equal("05/01/2026", DateInput.ToDisplay(new DateOnly(2026, 1, 5)));
}

public class VoucherNumberTests
{
    [Fact]
    public void Formats_and_parses()
    {
        string n = VoucherNumber.Format(VoucherType.PMT, new FiscalYear(2026), 42);
        Assert.Equal("PMT/2026-27/00042", n);
        Assert.True(VoucherNumber.TryParse(n, out VoucherType t, out FiscalYear fy, out int serial));
        Assert.Equal((VoucherType.PMT, 2026, 42), (t, fy.StartYear, serial));
    }
}

public class VoucherValidatorTests
{
    private static readonly Account Cash = new(1, "1001", "Cash", 1, Side.Dr, true, false);
    private static readonly Account Food = new(2, "5102", "Groceries", 2, Side.Dr, true, false);
    private static readonly Account Old = new(3, "5999", "Old", 2, Side.Dr, false, false);

    private static Account? Find(long id) => new[] { Cash, Food, Old }.FirstOrDefault(a => a.Id == id);

    private static VoucherDraft Draft(params DraftLine[] lines) => VoucherDraft.New(VoucherType.PMT, TestBooks.Nov26, "test", lines);

    [Fact]
    public void Balanced_voucher_passes() =>
        Assert.Empty(VoucherValidator.Validate(Draft(DraftLine.Dr(2, TestBooks.Rs(450)), DraftLine.Cr(1, TestBooks.Rs(450))), Find));

    [Fact]
    public void Unbalanced_voucher_names_the_difference()
    {
        var errors = VoucherValidator.Validate(Draft(DraftLine.Dr(2, TestBooks.Rs(450)), DraftLine.Cr(1, TestBooks.Rs(400))), Find);
        ValidationError e = Assert.Single(errors);
        Assert.Equal("Total", e.Field);
        Assert.Contains("₹50.00", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Needs_two_lines() =>
        Assert.Contains(VoucherValidator.Validate(Draft(DraftLine.Dr(2, TestBooks.Rs(1))), Find), e => e.Field == "Lines");

    [Fact]
    public void Line_cannot_have_both_sides()
    {
        var errors = VoucherValidator.Validate(
            Draft(new DraftLine(2, TestBooks.Rs(10), TestBooks.Rs(10)), DraftLine.Cr(1, TestBooks.Rs(0.01m)), DraftLine.Dr(1, TestBooks.Rs(0.01m))),
            Find);
        Assert.Contains(errors, e => e.LineIndex == 0 && e.Field == "Amount");
    }

    [Fact]
    public void Inactive_and_unknown_accounts_fail()
    {
        var errors = VoucherValidator.Validate(Draft(DraftLine.Dr(3, TestBooks.Rs(5)), DraftLine.Cr(99, TestBooks.Rs(5))), Find);
        Assert.Contains(errors, e => e.LineIndex == 0 && e.Message.Contains("deactivated", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.LineIndex == 1 && e.Field == "Account");
    }

    [Fact]
    public void Income_account_may_be_debited_for_a_refund()
    {
        var salary = new Account(4, "4001", "Salary", 3, Side.Cr, true, false);
        var errors = VoucherValidator.Validate(
            Draft(DraftLine.Dr(4, TestBooks.Rs(100)), DraftLine.Cr(1, TestBooks.Rs(100))),
            id => id == 4 ? salary : Find(id));
        Assert.Empty(errors);
    }
}
