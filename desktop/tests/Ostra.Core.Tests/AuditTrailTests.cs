using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.Core.Tests;

public class AuditTrailTests
{
    [Fact]
    public void An_update_shows_only_what_changed_with_the_earlier_value()
    {
        using var t = TestBooks.Create();
        var r = t.Trackers.SaveReminder(null, "Renew car insurance", new DateOnly(2026, 11, 28), Money.FromRupees(13800), "Insurance", string.Empty);
        t.Trackers.SaveReminder(r.Id, "Renew car insurance", new DateOnly(2026, 11, 30), Money.FromRupees(14200), "Insurance", string.Empty);
        t.Trackers.DeleteReminder(r.Id);

        var rows = t.AuditTrail.List().Where(i => i.Kind == "Bills and reminders").ToList();

        Assert.Equal(new[] { "Deleted", "Changed", "Added" }, rows.Select(i => i.Action));
        Assert.All(rows, i => Assert.Equal("Reminder: Renew car insurance", i.What));
        Assert.Equal(
            new[] { new AuditChange("Due date", "28/11/2026", "30/11/2026"), new AuditChange("Amount", "13,800.00", "14,200.00") },
            rows[1].Changes);
    }

    [Fact]
    public void A_posted_and_voided_entry_reads_in_plain_words()
    {
        using var t = TestBooks.Create();
        long Id(string code) => t.Accounts.FindAccountByCode(code)!.Id;
        var v = t.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 20), "Vegetables",
            DraftLine.Dr(Id("5102"), Money.FromRupees(450)), DraftLine.Cr(Id("1001"), Money.FromRupees(450), PaymentMode.Cash)));
        t.Vouchers.Void(v.Id, "Typed twice");

        var rows = t.AuditTrail.List().Where(i => i.Kind == "Entries").ToList();

        Assert.Equal($"Entry {v.Number}, 450.00", rows[0].What);
        Assert.Contains(new AuditChange("Status", "Posted", "Voided"), rows[0].Changes);
        Assert.Contains(new AuditChange("Reason for voiding", null, "Typed twice"), rows[0].Changes);
        string lines = rows[1].Changes.Single(c => c.Field == "Lines").After!;
        Assert.Contains("to 5102", lines);
        Assert.Contains("from 1001", lines);
        Assert.DoesNotContain(rows.SelectMany(i => i.Changes), c => c.Field.Contains("Id", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_kind_of_row_can_be_read()
    {
        using var t = TestBooks.Create();
        long cash = t.Accounts.FindAccountByCode("1001")!.Id;
        var fy = new FiscalYear(2026);
        t.Openings.Set(cash, fy, Money.FromRupees(5000), Side.Dr);
        t.Budgets.Set(fy, t.Accounts.FindAccountByCode("5102")!.Id, null, null, Money.FromRupees(60000));
        t.Pin.Set(string.Empty, "1234");
        var card = t.Trackers.SaveCard(null, "Travel card", 15, 5, null, null, string.Empty);
        t.Trackers.AddStatement(card.Id, new DateOnly(2026, 11, 15), new DateOnly(2026, 12, 5), Money.FromRupees(100), Money.FromRupees(10));

        var rows = t.AuditTrail.List();

        Assert.Contains(rows, i => i.What.StartsWith("Starting balance: 1001", StringComparison.Ordinal));
        Assert.Contains(rows, i => i.Action == "Added" && i.What.StartsWith("Budget: 5102", StringComparison.Ordinal));
        Assert.Contains(rows, i => i is { What: "PIN lock", Action: "Turned on" });
        Assert.Contains(rows, i => i.What == "Card statement: Travel card");
        Assert.NotEmpty(Export.Exporters.ToPdfBytes(AuditTrail.Report(rows, fy.Start, fy.End, DateTime.UnixEpoch)));
    }
}
