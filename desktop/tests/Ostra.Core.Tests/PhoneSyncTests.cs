using System.Text.Json;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using Xunit;

namespace Ostra.Core.Tests;

public class PhoneSyncTests
{
    private sealed class Clock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 11, 28, 6, 0, 0, DateTimeKind.Utc);
    }

    private readonly Clock _clock = new();
    private readonly Books _books;

    public PhoneSyncTests()
    {
        _books = Books.OpenInMemory(_clock);
    }

    private string Code(string name) => _books.Accounts.ListAccounts().First(a => a.Name == name).Code;

    private string Expense => _books.Accounts.ListAccounts().First(a => Nature(a) == GroupNature.Expense).Code;

    private string Cash => _books.Accounts.ListAccounts().First(_books.Accounts.IsCashOrBank).Code;

    private GroupNature Nature(Account a) => _books.Accounts.ListGroups().First(g => g.Id == a.GroupId).Nature;

    private string Entry(Guid uuid, string kind = "expense", string? account = null, string amount = "45000", string date = "2026-11-27") =>
        $$$"""{"schema_version":1,"uuid":"{{{uuid}}}","device_id":"d1","kind":"{{{kind}}}","payload":{"date":"{{{date}}}","amount_paise":{{{amount}}},"account_code":"{{{account ?? Expense}}}","paid_from_code":"{{{Cash}}}","payment_mode":"upi","ref":"UPI 1","narration":"Vegetables"}}""";

    private string Paired()
    {
        _books.Phones.SetPassword("secret1");
        PairCode code = _books.Phones.NewCode();
        return _books.Phones.Pair(code.Code, "secret1", "d1", "Pixel").Token!;
    }

    private SyncResponse Call(string method, string path, string? token, string body = "") =>
        SyncApi.Handle(_books, "PC", method, path, token, body);

    [Fact]
    public void A_code_works_once_and_only_hashes_are_stored()
    {
        _books.Phones.SetPassword("secret1");
        PairCode code = _books.Phones.NewCode();
        SyncResponse ok = Call("POST", "/v1/pair", null, $$"""{"pair_code":"{{code.Code}}","password":"secret1","device_id":"d1","device_name":"Pixel"}""");
        Assert.Equal(200, ok.Status);
        string token = JsonDocument.Parse(ok.Body).RootElement.GetProperty("token").GetString()!;
        Assert.Equal(410, _books.Phones.Pair(code.Code, "secret1", "d2", "Other").Status);
        Assert.Equal("d1", _books.Phones.Authorize(token));

        string everything = string.Join(" ", _books.Audit.List().Select(a => a.BeforeJson + a.AfterJson))
            + _books.Settings.Get("sync_password_hash") + _books.Database.Scalar("SELECT token_hash FROM sync_devices");
        Assert.DoesNotContain("secret1", everything);
        Assert.DoesNotContain(token, everything);
    }

    [Fact]
    public void Five_wrong_passwords_cancel_the_code_and_it_expires_after_five_minutes()
    {
        _books.Phones.SetPassword("secret1");
        PairCode code = _books.Phones.NewCode();
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(403, _books.Phones.Pair(code.Code, "nope", "d1", "Pixel").Status);
        }

        Assert.Equal(410, _books.Phones.Pair(code.Code, "nope", "d1", "Pixel").Status);
        Assert.Equal(410, _books.Phones.Pair(code.Code, "secret1", "d1", "Pixel").Status);

        code = _books.Phones.NewCode();
        _clock.UtcNow += TimeSpan.FromMinutes(5);
        Assert.Null(_books.Phones.CurrentCode);
        Assert.Equal(410, _books.Phones.Pair(code.Code, "secret1", "d1", "Pixel").Status);
    }

    [Fact]
    public void A_removed_phone_gets_401()
    {
        string token = Paired();
        Assert.Equal(200, Call("GET", "/v1/snapshot", token).Status);
        Assert.Equal(401, Call("GET", "/v1/snapshot", "wrong").Status);
        Assert.Equal(401, Call("POST", "/v1/entries", null, Entry(Guid.NewGuid())).Status);
        _books.Phones.Revoke(_books.Phones.Devices()[0].Id);
        Assert.Equal(401, Call("GET", "/v1/snapshot", token).Status);
    }

    [Fact]
    public void Entries_wait_in_the_inbox_and_a_resend_is_a_duplicate()
    {
        string token = Paired();
        var uuid = Guid.NewGuid();
        Assert.Contains("received", Call("POST", "/v1/entries", token, Entry(uuid)).Body);
        Assert.Contains("duplicate", Call("POST", "/v1/entries", token, Entry(uuid)).Body);
        Assert.Equal(1, _books.Inbox.PendingCount);
        Assert.Equal(400, Call("POST", "/v1/entries", token, "not json").Status);
        Assert.Equal(422, Call("POST", "/v1/entries", token, Entry(Guid.NewGuid(), kind: "loan")).Status);
        Assert.Equal(422, Call("POST", "/v1/entries", token, Entry(Guid.NewGuid(), amount: "-5")).Status);
        Assert.Equal(422, Call("POST", "/v1/entries", token, Entry(Guid.NewGuid(), date: "27/11/2026")).Status);
        Assert.Equal(200, Call("POST", "/v1/entries", token, Entry(Guid.NewGuid(), account: "9999")).Status);
        Assert.Equal(2, _books.Inbox.PendingCount);
        Assert.Equal("Account 9999 does not exist. Pick another.", _books.Inbox.Problem(_books.Inbox.Pending()[1]));
        Assert.Null(_books.Inbox.Problem(_books.Inbox.Pending()[0]));
    }

    [Fact]
    public void Posting_makes_one_phone_voucher_and_the_snapshot_reports_it()
    {
        string token = Paired();
        var posted = Guid.NewGuid();
        var rejected = Guid.NewGuid();
        Call("POST", "/v1/entries", token, Entry(posted));
        Call("POST", "/v1/entries", token, Entry(rejected));
        InboxItem item = _books.Inbox.Pending()[0];
        var accounts = _books.Accounts.ListAccounts();
        VoucherDraft draft = _books.Inbox.Draft(item.Uuid, item.Kind, item.Date!.Value, accounts.First(a => a.Code == item.AccountCode).Id,
            accounts.First(a => a.Code == item.PaidFromCode).Id, item.Amount, item.Mode, item.Reference, item.Narration);
        Voucher v = _books.Inbox.Post(item.Id, draft);
        Assert.Equal(VoucherType.PMT, v.Type);
        Assert.Equal(VoucherSource.Phone, v.Source);
        Assert.Equal(posted, v.Uuid);
        Assert.Throws<MasterDataException>(() => _books.Inbox.Post(item.Id, draft));
        _books.Inbox.Reject(_books.Inbox.Pending()[0].Id, "Entered twice");

        JsonElement snapshot = JsonDocument.Parse(Call("GET", "/v1/snapshot", token).Body).RootElement;
        Assert.Equal("2026-27", snapshot.GetProperty("fy").GetString());
        Assert.Equal(45000, snapshot.GetProperty("month").GetProperty("expense_paise").GetInt64());
        JsonElement history = snapshot.GetProperty("history");
        Assert.Equal(6, history.GetArrayLength());
        Assert.Equal("2026-06", history[0].GetProperty("period").GetString());
        Assert.Equal(45000, history[5].GetProperty("expense_paise").GetInt64());
        JsonElement spent = Assert.Single(snapshot.GetProperty("expense_by_account").EnumerateArray());
        Assert.Equal("2026-11", spent.GetProperty("period").GetString());
        Assert.Equal(45000, spent.GetProperty("amount_paise").GetInt64());
        JsonElement status = snapshot.GetProperty("inbox_status");
        Assert.Equal(v.Number, status[0].GetProperty("number").GetString());
        Assert.Equal("Entered twice", status[1].GetProperty("reason").GetString());
        JsonElement cash = snapshot.GetProperty("balances")[0];
        Assert.True(cash.TryGetProperty("balance_paise", out _));
        Assert.Contains(snapshot.GetProperty("accounts").EnumerateArray(), a => a.GetProperty("uses").GetInt64() == 1);
        Assert.Equal(JsonValueKind.Array, snapshot.GetProperty("reminders").ValueKind);
    }

    [Fact]
    public void A_broken_character_does_not_block_the_inbox()
    {
        string token = Paired();
        Call("POST", "/v1/entries", token, Entry(Guid.NewGuid()).Replace("Vegetables", "x\\ud83d", StringComparison.Ordinal));

        Assert.Equal(string.Empty, Assert.Single(_books.Inbox.Pending()).Narration);
        Assert.Equal(200, Call("GET", "/v1/snapshot", token).Status);
    }

    [Fact]
    public void The_audit_trail_names_phone_changes()
    {
        string token = Paired();
        Call("POST", "/v1/entries", token, Entry(Guid.NewGuid()));
        _books.Inbox.Reject(_books.Inbox.Pending()[0].Id, "Not ours");
        _books.Phones.Revoke(_books.Phones.Devices()[0].Id);

        var items = _books.AuditTrail.List().Take(5).Select(i => $"{i.Action}|{i.What}").ToList();

        Assert.Equal(new[] { "Removed|Phone: Pixel", "Rejected|Phone entry", "Received|Phone entry", "Connected|Phone: Pixel", "Added|Sync password" }, items);
    }
}
