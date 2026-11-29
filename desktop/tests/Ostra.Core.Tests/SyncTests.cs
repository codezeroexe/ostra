using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using Ostra.Core.Sync;
using static Ostra.Core.Tests.TestBooks;

namespace Ostra.Core.Tests;

public class SyncTests
{
    private const string Password = "tea-at-four";

    /// <summary>An entry exactly as the iOS app's <c>Entry.json()</c> writes it (sorted keys).</summary>
    private static string EntryJson(
        Guid? uuid = null,
        long paise = 45000,
        string account = "5102",
        string from = "1001",
        string kind = "expense",
        string mode = "upi",
        string date = "2026-11-26",
        int version = 1) =>
        "{\"created_at\":\"2026-11-26T09:30:00Z\",\"device_id\":\"iphone-ab12cd34\",\"kind\":\"" + kind + "\"," +
        "\"payload\":{\"account_code\":\"" + account + "\",\"amount_paise\":" + paise + ",\"date\":\"" + date + "\",\"narration\":\"Vegetables\"," +
        "\"paid_from_code\":\"" + from + "\",\"payment_mode\":\"" + mode + "\",\"ref\":\"\"},\"schema_version\":" + version + "," +
        "\"uuid\":\"" + (uuid ?? Guid.NewGuid()).ToString().ToLowerInvariant() + "\"}";

    private static string GroceriesCode(Books books) =>
        books.Accounts.ListAccounts().First(a => a.Name.Contains("Grocer", StringComparison.OrdinalIgnoreCase)).Code;

    // ---- Entries --------------------------------------------------------

    [Fact]
    public void Reads_the_entry_the_phone_writes()
    {
        var uuid = Guid.NewGuid();
        Assert.True(PhoneEntry.TryParse(EntryJson(uuid), out PhoneEntry? entry, out string reason), reason);
        Assert.Equal(uuid, entry!.Uuid);
        Assert.Equal(PhoneEntryKind.Expense, entry.Kind);
        Assert.Equal(new DateOnly(2026, 11, 26), entry.Date);
        Assert.Equal(Rs(450), entry.Amount);
        Assert.Equal("5102", entry.AccountCode);
        Assert.Equal("1001", entry.PaidFromCode);
        Assert.Equal(PaymentMode.Upi, entry.Mode);
        Assert.Equal("Vegetables", entry.Narration);
    }

    [Theory]
    [InlineData(0, "expense", "upi", "2026-11-26", 1, "more than zero")]
    [InlineData(-5, "expense", "upi", "2026-11-26", 1, "more than zero")]
    [InlineData(1_000_000_001, "expense", "upi", "2026-11-26", 1, "on the computer")]
    [InlineData(100, "transfer", "upi", "2026-11-26", 1, "not supported")]
    [InlineData(100, "gift", "upi", "2026-11-26", 1, "unknown kind")]
    [InlineData(100, "expense", "barter", "2026-11-26", 1, "payment mode")]
    [InlineData(100, "expense", "1", "2026-11-26", 1, "payment mode")]
    [InlineData(100, "expense", "upi", "26/11/2026", 1, "date")]
    [InlineData(100, "expense", "upi", "2026-11-26", 2, "newer version")]
    public void Refuses_entries_it_cannot_take_with_a_reason(long paise, string kind, string mode, string date, int version, string expected)
    {
        Assert.False(PhoneEntry.TryParse(EntryJson(paise: paise, kind: kind, mode: mode, date: date, version: version), out _, out string reason));
        Assert.Contains(expected, reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"schema_version\":1}")]
    [InlineData("{\"schema_version\":1,\"uuid\":\"x\",\"kind\":\"expense\",\"payload\":{}}")]
    public void Refuses_malformed_entries(string json) => Assert.False(PhoneEntry.TryParse(json, out _, out _));

    // ---- Inbox ----------------------------------------------------------

    [Fact]
    public void Receiving_the_same_entry_twice_stores_it_once()
    {
        using Books books = Create();
        var uuid = Guid.NewGuid();
        string json = EntryJson(uuid);
        PhoneEntry.TryParse(json, out PhoneEntry? entry, out _);

        Assert.Equal(ReceiveResult.Received, books.Inbox.Receive(entry!, "iphone-1", json));
        Assert.Equal(ReceiveResult.Duplicate, books.Inbox.Receive(entry!, "iphone-1", json));
        InboxItem item = Assert.Single(books.Inbox.List());
        Assert.Equal(InboxStatus.Waiting, item.Status);
        Assert.Equal(1, books.Inbox.WaitingCount);
        Assert.Empty(books.Vouchers.List(new VoucherFilter()));
    }

    [Fact]
    public void Posting_an_expense_makes_a_phone_payment_voucher_with_the_phones_uuid()
    {
        using Books books = Create();
        var uuid = Guid.NewGuid();
        string json = EntryJson(uuid, account: GroceriesCode(books));
        PhoneEntry.TryParse(json, out PhoneEntry? entry, out _);
        books.Inbox.Receive(entry!, "iphone-1", json);
        InboxItem item = books.Inbox.List().Single();

        Voucher v = books.Inbox.Post(item.Id, books.Id(GroceriesCode(books)), books.Id("1001"), item.Date, item.Narration, item.Mode);

        Assert.Equal(VoucherType.PMT, v.Type);
        Assert.Equal(VoucherSource.Phone, v.Source);
        Assert.Equal(uuid, v.Uuid);
        Assert.Equal("PMT/2026-27/00001", v.Number);
        Assert.Equal(Rs(450), v.TotalDebit);
        Assert.Equal(PaymentMode.Upi, v.Lines.Single(l => l.AccountId == books.Id("1001")).PaymentMode);

        InboxItem posted = books.Inbox.Get(item.Id);
        Assert.Equal(InboxStatus.Posted, posted.Status);
        Assert.Equal(v.Number, posted.VoucherNumber);
        Assert.Equal(0, books.Inbox.WaitingCount);

        var again = Assert.Throws<MasterDataException>(() => books.Inbox.Post(item.Id, books.Id(GroceriesCode(books)), books.Id("1001"), item.Date, item.Narration, item.Mode));
        Assert.Contains(v.Number, again.Message, StringComparison.Ordinal);
        Assert.Single(books.Vouchers.List(new VoucherFilter()));
        Assert.Contains(books.Audit.List("sync_inbox"), a => a.Action == "post");
    }

    [Fact]
    public void Posting_income_makes_a_receipt_into_cash_or_bank()
    {
        using Books books = Create();
        string json = EntryJson(kind: "income", account: "4101", from: "1101", mode: "bank");
        PhoneEntry.TryParse(json, out PhoneEntry? entry, out _);
        books.Inbox.Receive(entry!, "iphone-1", json);
        InboxItem item = books.Inbox.List().Single();

        Voucher v = books.Inbox.Post(item.Id, books.Id("4101"), books.Id("1101"), item.Date, "Interest", item.Mode);

        Assert.Equal(VoucherType.RCT, v.Type);
        Assert.Equal(Rs(450), v.Lines.Single(l => l.AccountId == books.Id("1101")).Debit);
    }

    [Fact]
    public void Posting_needs_a_cash_bank_or_card_account_to_pay_from()
    {
        using Books books = Create();
        string json = EntryJson();
        PhoneEntry.TryParse(json, out PhoneEntry? entry, out _);
        books.Inbox.Receive(entry!, "iphone-1", json);
        InboxItem item = books.Inbox.List().Single();

        Assert.Throws<MasterDataException>(() => books.Inbox.Post(item.Id, books.Id(GroceriesCode(books)), books.Id("1201"), item.Date, "", null));
        Voucher card = books.Inbox.Post(item.Id, books.Id(GroceriesCode(books)), books.Id("2101"), item.Date, "", PaymentMode.Card);
        Assert.Equal(Rs(450), card.Lines.Single(l => l.AccountId == books.Id("2101")).Credit);
    }

    [Fact]
    public void A_post_that_fails_leaves_the_entry_waiting()
    {
        using Books books = Create();
        string json = EntryJson();
        PhoneEntry.TryParse(json, out PhoneEntry? entry, out _);
        books.Inbox.Receive(entry!, "iphone-1", json);
        InboxItem item = books.Inbox.List().Single();

        // A date more than a financial year away is refused by the voucher rules.
        Assert.ThrowsAny<Exception>(() => books.Inbox.Post(item.Id, books.Id(GroceriesCode(books)), books.Id("1001"), new DateOnly(2030, 1, 1), "", null));
        Assert.Equal(InboxStatus.Waiting, books.Inbox.Get(item.Id).Status);
        Assert.Empty(books.Vouchers.List(new VoucherFilter()));
    }

    [Fact]
    public void Rejecting_needs_a_reason_and_can_be_undone()
    {
        using Books books = Create();
        string json = EntryJson();
        PhoneEntry.TryParse(json, out PhoneEntry? entry, out _);
        books.Inbox.Receive(entry!, "iphone-1", json);
        long id = books.Inbox.List().Single().Id;

        Assert.Throws<MasterDataException>(() => books.Inbox.Reject(id, "  "));
        books.Inbox.Reject(id, "Entered twice");
        Assert.Equal(InboxStatus.Rejected, books.Inbox.Get(id).Status);
        Assert.Equal("Entered twice", books.Inbox.Get(id).Reason);
        Assert.Throws<MasterDataException>(() => books.Inbox.Post(id, books.Id(GroceriesCode(books)), books.Id("1001"), Nov26, "", null));

        books.Inbox.Restore(id);
        Assert.Equal(InboxStatus.Waiting, books.Inbox.Get(id).Status);
        Assert.Null(books.Inbox.Get(id).Reason);
    }

    // ---- Pairing --------------------------------------------------------

    [Fact]
    public void Password_is_kept_as_a_salted_hash()
    {
        using Books books = Create();
        Assert.False(books.Pairing.HasPassword);
        Assert.Throws<MasterDataException>(() => books.Pairing.SetPassword("12345"));

        books.Pairing.SetPassword(Password);
        string stored = books.Settings.Get(SyncPairing.PasswordKey)!;
        Assert.DoesNotContain(Password, stored, StringComparison.Ordinal);
        Assert.StartsWith("pbkdf2-sha256$", stored, StringComparison.Ordinal);
        Assert.True(books.Pairing.CheckPassword(Password));
        Assert.False(books.Pairing.CheckPassword("tea-at-five"));

        books.Pairing.SetPassword(Password);
        Assert.NotEqual(stored, books.Settings.Get(SyncPairing.PasswordKey));
    }

    [Fact]
    public void Server_id_and_port_are_kept()
    {
        using Books books = Create();
        string id = books.Pairing.ServerId;
        Assert.Equal(32, id.Length);
        Assert.Equal(id, books.Pairing.ServerId);
        Assert.Equal(SyncPairing.DefaultPort, books.Pairing.Port);
        books.Pairing.Port = 50000;
        Assert.Equal(50000, books.Pairing.Port);
    }

    [Fact]
    public void A_pairing_code_works_once_and_the_token_identifies_the_phone()
    {
        using Books books = Create();
        books.Pairing.SetPassword(Password);
        var codes = new PairingCodes();
        string code = codes.Create();

        string? token = books.Pairing.Pair(codes, code, Password, "iphone-1", "Hari's iPhone", out _);
        Assert.NotNull(token);
        Assert.Equal("iphone-1", books.Pairing.Authenticate(token)!.DeviceId);
        Assert.NotNull(books.Pairing.Devices().Single().LastSeenAt);
        Assert.DoesNotContain(books.Database.Query("SELECT token_hash FROM sync_devices", r => r.GetString(0)), h => h == token);

        Assert.Null(books.Pairing.Pair(codes, code, Password, "iphone-2", "Other", out PairFailure failure));
        Assert.Equal(PairFailure.CodeGone, failure);
        Assert.Null(books.Pairing.Authenticate("made-up"));
        Assert.Null(books.Pairing.Authenticate(null));
    }

    [Fact]
    public void Pairing_again_replaces_the_old_token()
    {
        using Books books = Create();
        books.Pairing.SetPassword(Password);
        var codes = new PairingCodes();
        string first = books.Pairing.Pair(codes, codes.Create(), Password, "iphone-1", "iPhone", out _)!;
        string second = books.Pairing.Pair(codes, codes.Create(), Password, "iphone-1", "iPhone", out _)!;

        Assert.Null(books.Pairing.Authenticate(first));
        Assert.NotNull(books.Pairing.Authenticate(second));
        Assert.Single(books.Pairing.Devices());
    }

    [Fact]
    public void Wrong_passwords_burn_the_code()
    {
        using Books books = Create();
        books.Pairing.SetPassword(Password);
        var codes = new PairingCodes();
        string code = codes.Create();

        for (int i = 0; i < PairingCodes.MaxWrongPasswords; i++)
        {
            Assert.Null(books.Pairing.Pair(codes, code, "guess" + i, "iphone-1", "iPhone", out PairFailure failure));
            Assert.Equal(PairFailure.WrongPassword, failure);
        }

        Assert.Null(books.Pairing.Pair(codes, code, Password, "iphone-1", "iPhone", out PairFailure last));
        Assert.Equal(PairFailure.CodeGone, last);
    }

    [Fact]
    public void Codes_expire()
    {
        using Books books = Create();
        books.Pairing.SetPassword(Password);
        DateTime now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var codes = new PairingCodes(() => now);
        string code = codes.Create();
        now += PairingCodes.Lifetime + TimeSpan.FromSeconds(1);

        Assert.Null(books.Pairing.Pair(codes, code, Password, "iphone-1", "iPhone", out PairFailure failure));
        Assert.Equal(PairFailure.CodeGone, failure);
    }

    [Fact]
    public void Removing_a_phone_stops_its_token()
    {
        using Books books = Create();
        books.Pairing.SetPassword(Password);
        var codes = new PairingCodes();
        string token = books.Pairing.Pair(codes, codes.Create(), Password, "iphone-1", "iPhone", out _)!;

        books.Pairing.Remove(books.Pairing.Devices().Single().Id);
        Assert.Null(books.Pairing.Authenticate(token));
        Assert.Contains(books.Audit.List("sync_devices"), a => a.Action == "unpair");
    }

    [Fact]
    public void Pairing_qr_round_trips_with_the_phones_field_names()
    {
        var qr = new PairingQr(1, "abc", "Ostra", new[] { "192.168.1.5" }, 47823, "ff00", "CODE123456");
        using JsonDocument doc = JsonDocument.Parse(qr.ToJson());
        foreach (string key in new[] { "v", "server_id", "name", "hosts", "port", "cert_sha256", "pair_code" })
        {
            Assert.True(doc.RootElement.TryGetProperty(key, out _), key);
        }

        Assert.Equal(qr.ServerId, PairingQr.Parse(qr.ToJson())!.ServerId);
        Assert.Null(PairingQr.Parse("{\"v\":2}"));
    }

    // ---- Snapshot -------------------------------------------------------

    [Fact]
    public void Snapshot_has_what_the_phone_reads()
    {
        using Books books = Create();
        string groceries = GroceriesCode(books);
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 1), "Salary", DraftLine.Dr(books.Id("1101"), Rs(85000)), DraftLine.Cr(books.Id("4001"), Rs(85000))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 20), "Veg", DraftLine.Dr(books.Id(groceries), Rs(1200)), DraftLine.Cr(books.Id("1001"), Rs(1200))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 10, 20), "Veg", DraftLine.Dr(books.Id(groceries), Rs(800)), DraftLine.Cr(books.Id("1101"), Rs(800))));
        books.Budgets.Set(FiscalYear.For(Nov26), books.Id(groceries), null, 11, Rs(1300));
        books.Trackers.SaveReminder(null, "Car insurance", new DateOnly(2026, 12, 5), Rs(9000), "Insurance", "");
        books.Trackers.SaveReminder(null, "Far away", new DateOnly(2027, 6, 1), null, "Other", "");

        string mine = EntryJson();
        PhoneEntry.TryParse(mine, out PhoneEntry? entry, out _);
        books.Inbox.Receive(entry!, "iphone-1", mine);
        string theirs = EntryJson();
        PhoneEntry.TryParse(theirs, out PhoneEntry? other, out _);
        books.Inbox.Receive(other!, "iphone-2", theirs);

        using JsonDocument doc = JsonDocument.Parse(new PhoneSnapshot(books).ToJson("iphone-1"));
        JsonElement root = doc.RootElement;

        Assert.Equal(1, root.GetProperty("schema_version").GetInt32());
        Assert.Equal("2026-27", root.GetProperty("fy").GetString());
        Assert.Equal("2026-11-26T10:00:00Z", root.GetProperty("generated_at").GetString());

        var accounts = root.GetProperty("accounts").EnumerateArray().ToList();
        JsonElement cash = accounts.Single(a => a.GetProperty("code").GetString() == "1001");
        Assert.Equal("cash", cash.GetProperty("kind").GetString());
        Assert.Equal("Dr", cash.GetProperty("nature").GetString());
        Assert.Equal("Cash and bank", cash.GetProperty("group").GetString());
        Assert.Equal("bank", accounts.Single(a => a.GetProperty("code").GetString() == "1101").GetProperty("kind").GetString());
        Assert.Equal("card", accounts.Single(a => a.GetProperty("code").GetString() == "2101").GetProperty("kind").GetString());
        JsonElement grocer = accounts.Single(a => a.GetProperty("code").GetString() == groceries);
        Assert.Equal("expense", grocer.GetProperty("kind").GetString());
        Assert.Equal(2, grocer.GetProperty("uses").GetInt32());
        Assert.DoesNotContain(accounts, a => a.GetProperty("code").GetString() == "3001");

        var balances = root.GetProperty("balances").EnumerateArray().ToDictionary(b => b.GetProperty("code").GetString()!);
        Assert.Equal(Rs(1200).Paise, balances["1001"].GetProperty("balance_paise").GetInt64());
        Assert.Equal("Cr", balances["1001"].GetProperty("side").GetString());
        Assert.Equal(Rs(84200).Paise, balances["1101"].GetProperty("balance_paise").GetInt64());

        JsonElement month = root.GetProperty("month");
        Assert.Equal("2026-11", month.GetProperty("period").GetString());
        Assert.Equal(Rs(85000).Paise, month.GetProperty("income_paise").GetInt64());
        Assert.Equal(Rs(1200).Paise, month.GetProperty("expense_paise").GetInt64());

        var history = root.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(PhoneSnapshot.HistoryMonths, history.Count);
        Assert.Equal("2026-06", history[0].GetProperty("period").GetString());
        Assert.Equal(Rs(800).Paise, history[4].GetProperty("expense_paise").GetInt64());

        JsonElement budget = Assert.Single(root.GetProperty("budgets").EnumerateArray());
        Assert.Equal("month", budget.GetProperty("period").GetString());
        Assert.Equal("near", budget.GetProperty("state").GetString());
        Assert.DoesNotContain(groceries, budget.GetProperty("name").GetString(), StringComparison.Ordinal);

        JsonElement due = Assert.Single(root.GetProperty("reminders").EnumerateArray());
        Assert.Equal("Car insurance", due.GetProperty("title").GetString());
        Assert.Equal("2026-12-05", due.GetProperty("due_date").GetString());
        Assert.Equal(Rs(9000).Paise, due.GetProperty("amount_paise").GetInt64());
        Assert.StartsWith("Reminder:", due.GetProperty("id").GetString(), StringComparison.Ordinal);
        Assert.EndsWith(":2026-12-05", due.GetProperty("id").GetString(), StringComparison.Ordinal);

        JsonElement status = Assert.Single(root.GetProperty("inbox_status").EnumerateArray());
        Assert.Equal(entry!.Uuid.ToString(), status.GetProperty("uuid").GetString());
        Assert.Equal("waiting", status.GetProperty("status").GetString());

        var spend = root.GetProperty("expense_by_account").EnumerateArray().ToList();
        Assert.Contains(spend, s => s.GetProperty("period").GetString() == "2026-11" && s.GetProperty("amount_paise").GetInt64() == Rs(1200).Paise);
        Assert.Contains(spend, s => s.GetProperty("period").GetString() == "2026-10" && s.GetProperty("amount_paise").GetInt64() == Rs(800).Paise);
    }

    [Fact]
    public void Snapshot_shows_the_voucher_number_once_posted_and_the_reason_once_rejected()
    {
        using Books books = Create();
        string a = EntryJson(account: GroceriesCode(books));
        string b = EntryJson();
        PhoneEntry.TryParse(a, out PhoneEntry? ea, out _);
        PhoneEntry.TryParse(b, out PhoneEntry? eb, out _);
        books.Inbox.Receive(ea!, "iphone-1", a);
        books.Inbox.Receive(eb!, "iphone-1", b);
        InboxItem first = books.Inbox.List().Single(i => i.Uuid == ea!.Uuid);
        InboxItem second = books.Inbox.List().Single(i => i.Uuid == eb!.Uuid);
        books.Inbox.Post(first.Id, books.Id(GroceriesCode(books)), books.Id("1001"), first.Date, "", null);
        books.Inbox.Reject(second.Id, "Entered twice");

        using JsonDocument doc = JsonDocument.Parse(new PhoneSnapshot(books).ToJson("iphone-1"));
        var rows = doc.RootElement.GetProperty("inbox_status").EnumerateArray().ToDictionary(r => r.GetProperty("uuid").GetString()!);
        Assert.Equal("posted", rows[ea!.Uuid.ToString()].GetProperty("status").GetString());
        Assert.Equal("PMT/2026-27/00001", rows[ea.Uuid.ToString()].GetProperty("number").GetString());
        Assert.Equal("rejected", rows[eb!.Uuid.ToString()].GetProperty("status").GetString());
        Assert.Equal("Entered twice", rows[eb.Uuid.ToString()].GetProperty("reason").GetString());
    }

    [Fact]
    public void Snapshot_of_empty_books_still_lists_cash_and_bank()
    {
        using Books books = Create();
        using JsonDocument doc = JsonDocument.Parse(new PhoneSnapshot(books).ToJson("iphone-1"));
        Assert.Contains(doc.RootElement.GetProperty("balances").EnumerateArray(), b => b.GetProperty("code").GetString() == "1001" && b.GetProperty("balance_paise").GetInt64() == 0);
        Assert.Equal(0, doc.RootElement.GetProperty("month").GetProperty("expense_paise").GetInt64());
    }

    // ---- API ------------------------------------------------------------

    [Fact]
    public void Api_pairs_then_takes_entries_and_serves_the_snapshot()
    {
        using Books books = Create();
        books.Pairing.SetPassword(Password);
        var codes = new PairingCodes();
        var api = new SyncApi(books, codes);
        var received = new List<Guid>();
        api.EntryReceived += received.Add;

        Assert.Equal(410, api.Handle("POST", "/v1/pair", null, Pair("NOPE", Password)).Status);
        string code = codes.Create();
        Assert.Equal(403, api.Handle("POST", "/v1/pair", null, Pair(code, "wrong")).Status);
        SyncResponse paired = api.Handle("POST", "/v1/pair", null, Pair(code, Password));
        Assert.Equal(200, paired.Status);
        string token = JsonDocument.Parse(paired.Json).RootElement.GetProperty("token").GetString()!;
        string bearer = "Bearer " + token;

        Assert.Equal(401, api.Handle("GET", "/v1/snapshot", null, "").Status);
        Assert.Equal(401, api.Handle("GET", "/v1/snapshot", "Bearer nope", "").Status);
        Assert.Equal(200, api.Handle("GET", "/v1/snapshot", bearer, "").Status);

        var uuid = Guid.NewGuid();
        SyncResponse sent = api.Handle("POST", "/v1/entries", bearer, EntryJson(uuid));
        Assert.Equal(200, sent.Status);
        Assert.Equal("received", JsonDocument.Parse(sent.Json).RootElement.GetProperty("status").GetString());
        SyncResponse again = api.Handle("POST", "/v1/entries", bearer, EntryJson(uuid));
        Assert.Equal("duplicate", JsonDocument.Parse(again.Json).RootElement.GetProperty("status").GetString());
        Assert.Equal(new[] { uuid }, received);

        SyncResponse bad = api.Handle("POST", "/v1/entries", bearer, EntryJson(paise: 0));
        Assert.Equal(422, bad.Status);
        Assert.Contains("zero", JsonDocument.Parse(bad.Json).RootElement.GetProperty("reason").GetString(), StringComparison.Ordinal);

        Assert.Equal(404, api.Handle("GET", "/v1/other", bearer, "").Status);
        Assert.Equal(405, api.Handle("GET", "/v1/entries", bearer, "").Status);
        Assert.Equal(400, api.Handle("POST", "/v1/pair", null, "{").Status);
    }

    private static string Pair(string code, string password) =>
        JsonSerializer.Serialize(new Dictionary<string, string> { ["pair_code"] = code, ["password"] = password, ["device_id"] = "iphone-1", ["device_name"] = "Hari's iPhone" });

    // ---- Certificate and HTTPS ------------------------------------------

    [Fact]
    public void Certificate_is_made_once_and_kept_outside_the_books()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ostra-sync-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var first = SyncCertificate.LoadOrCreate(folder);
            using var second = SyncCertificate.LoadOrCreate(folder);
            Assert.True(first.HasPrivateKey);
            Assert.Equal(SyncCertificate.Sha256(first), SyncCertificate.Sha256(second));
            Assert.Matches("^[0-9a-f]{64}$", SyncCertificate.Sha256(first));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(folder, SyncCertificate.FileName)));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Phone_talks_to_the_server_over_pinned_https()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ostra-sync-" + Guid.NewGuid().ToString("N"));
        try
        {
            using Books books = Create();
            books.Pairing.SetPassword(Password);
            using var cert = SyncCertificate.LoadOrCreate(folder);
            string pin = SyncCertificate.Sha256(cert);
            var codes = new PairingCodes();
            await using var server = new SyncServer(new SyncApi(books, codes), cert, 0, IPAddress.Loopback);
            server.Start();

            // The phone trusts the certificate only by its SHA-256 from the QR code, as the iOS app's Pin delegate does.
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, c, _, _) => c is not null && Convert.ToHexString(SHA256.HashData(c.RawData)).ToLowerInvariant() == pin,
            };
            using var http = new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{server.Port}/") };

            using HttpResponseMessage pair = await http.PostAsync("v1/pair", new StringContent(Pair(codes.Create(), Password), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, pair.StatusCode);
            string token = JsonDocument.Parse(await pair.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString()!;
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using HttpResponseMessage sent = await http.PostAsync("v1/entries", new StringContent(EntryJson(), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
            Assert.Contains("received", await sent.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            using HttpResponseMessage snap = await http.GetAsync("v1/snapshot");
            Assert.Equal(HttpStatusCode.OK, snap.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await snap.Content.ReadAsStringAsync());
            Assert.Equal("waiting", doc.RootElement.GetProperty("inbox_status")[0].GetProperty("status").GetString());

            using var unpinned = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => false })
            {
                BaseAddress = http.BaseAddress,
            };
            await Assert.ThrowsAsync<HttpRequestException>(() => unpinned.GetAsync("v1/snapshot"));

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "made-up");
            using HttpResponseMessage denied = await http.GetAsync("v1/snapshot");
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

            Assert.Equal(1, books.Inbox.WaitingCount);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Server_refuses_oversized_bodies()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ostra-sync-" + Guid.NewGuid().ToString("N"));
        try
        {
            using Books books = Create();
            using var cert = SyncCertificate.LoadOrCreate(folder);
            await using var server = new SyncServer(new SyncApi(books, new PairingCodes()), cert, 0, IPAddress.Loopback);
            server.Start();
            // Only the head is sent: the server must answer from Content-Length alone, without reading the body.
            using var tcp = new System.Net.Sockets.TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
            await using var ssl = new System.Net.Security.SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync("127.0.0.1");
            await ssl.WriteAsync(Encoding.ASCII.GetBytes($"POST /v1/entries HTTP/1.1\r\nHost: x\r\nContent-Length: {SyncServer.MaxBodyBytes + 1}\r\n\r\n"));
            using var reader = new StreamReader(ssl);
            Assert.StartsWith("HTTP/1.1 413", await reader.ReadLineAsync(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Books_open_at_schema_version_4()
    {
        using Books books = Create();
        Assert.Equal(4, books.Database.SchemaVersion);
    }

    [Fact]
    public void Local_addresses_put_home_network_first()
    {
        Assert.True(SyncServer.IsPrivate(IPAddress.Parse("192.168.1.4")));
        Assert.True(SyncServer.IsPrivate(IPAddress.Parse("10.0.0.2")));
        Assert.True(SyncServer.IsPrivate(IPAddress.Parse("172.20.1.1")));
        Assert.False(SyncServer.IsPrivate(IPAddress.Parse("8.8.8.8")));
        Assert.DoesNotContain(SyncServer.LocalAddresses(), a => a.StartsWith("127.", StringComparison.Ordinal));
    }
}
