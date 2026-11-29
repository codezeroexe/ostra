using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Sync;
using Ostra.ViewModels;

namespace Ostra.ViewModels.Tests;

/// <summary>Stands in for the Wi-Fi server, so the screens can be tested without opening a port.</summary>
internal sealed class FakePhoneSync : IPhoneSync
{
    public bool IsRunning { get; private set; }

    public string? Problem { get; set; }

    public bool FailToStart { get; set; }

    public int Port => 47823;

    public string CertificatePin => new string('a', 64);

    public bool IsAdvertised => false;

    public PairingCodes Codes { get; } = new();

    public List<string> Hosts { get; } = new() { "192.168.1.20" };

    public IReadOnlyList<string> Addresses() => Hosts;

    public bool Start()
    {
        if (FailToStart)
        {
            Problem = "Another program is using port 47823.";
            return false;
        }

        IsRunning = true;
        return true;
    }

    public void Stop() => IsRunning = false;

    public event Action<Guid>? EntryReceived;

    public event Action<string>? DevicePaired;

    public void RaiseEntry(Guid uuid) => EntryReceived?.Invoke(uuid);

    public void RaisePaired(string name) => DevicePaired?.Invoke(name);
}

internal static class PhoneHelpers
{
    public static string EntryJson(Guid uuid, string kind = "expense", long paise = 45000, string account = "5102", string from = "1001", string mode = "cash") =>
        "{\"created_at\":\"2026-11-26T09:30:00Z\",\"device_id\":\"iphone-1\",\"kind\":\"" + kind + "\"," +
        "\"payload\":{\"account_code\":\"" + account + "\",\"amount_paise\":" + paise + ",\"date\":\"2026-11-25\",\"narration\":\"Vegetables\"," +
        "\"paid_from_code\":\"" + from + "\",\"payment_mode\":\"" + mode + "\",\"ref\":\"\"},\"schema_version\":1," +
        "\"uuid\":\"" + uuid.ToString().ToLowerInvariant() + "\"}";

    public static Guid Receive(Books books, string kind = "expense", string account = "5102", string from = "1001", string mode = "cash")
    {
        var uuid = Guid.NewGuid();
        string json = EntryJson(uuid, kind, account: account, from: from, mode: mode);
        Assert.True(PhoneEntry.TryParse(json, out PhoneEntry? entry, out string reason), reason);
        books.Inbox.Receive(entry!, "iphone-1", json);
        return uuid;
    }
}

public class PhoneViewModelTests
{
    [Fact]
    public void Sync_needs_a_password_before_it_turns_on()
    {
        using Books books = Helpers.NewBooks();
        var sync = new FakePhoneSync();
        var vm = new PhoneViewModel(books, sync);

        vm.TurnOnCommand.Execute(null);
        Assert.False(sync.IsRunning);
        Assert.True(vm.StatusIsError);

        vm.NewPassword = "garden42";
        vm.ConfirmPassword = "garden42";
        vm.SetPasswordCommand.Execute(null);
        Assert.True(vm.HasPassword);
        Assert.Equal(string.Empty, vm.NewPassword);

        vm.TurnOnCommand.Execute(null);
        Assert.True(sync.IsRunning);
        Assert.True(books.Pairing.Enabled);
        Assert.True(vm.CanShowCode);
        Assert.Contains("192.168.1.20", vm.SyncState);
    }

    [Fact]
    public void Passwords_that_differ_are_refused()
    {
        using Books books = Helpers.NewBooks();
        var vm = new PhoneViewModel(books, new FakePhoneSync()) { NewPassword = "garden42", ConfirmPassword = "garden43" };
        vm.SetPasswordCommand.Execute(null);
        Assert.False(vm.HasPassword);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public void Shows_why_sync_could_not_start()
    {
        using Books books = Helpers.NewBooks();
        books.Pairing.SetPassword("garden42");
        var vm = new PhoneViewModel(books, new FakePhoneSync { FailToStart = true });
        vm.TurnOnCommand.Execute(null);
        Assert.True(vm.StatusIsError);
        Assert.Contains("port", vm.SyncState);
        Assert.False(books.Pairing.Enabled);
    }

    [Fact]
    public void The_code_holds_what_the_phone_needs_and_pairs_once()
    {
        using Books books = Helpers.NewBooks();
        books.Pairing.SetPassword("garden42");
        var sync = new FakePhoneSync();
        var vm = new PhoneViewModel(books, sync);
        vm.TurnOnCommand.Execute(null);

        vm.ShowCodeCommand.Execute(null);
        Assert.True(vm.IsShowingCode);
        PairingQr qr = PairingQr.Parse(vm.QrPayload)!;
        Assert.Equal(1, qr.Version);
        Assert.Equal(books.Pairing.ServerId, qr.ServerId);
        Assert.Equal(new[] { "192.168.1.20" }, qr.Hosts);
        Assert.Equal(47823, qr.Port);
        Assert.Equal(sync.CertificatePin, qr.CertSha256);
        Assert.Equal(vm.CodeText, qr.PairCode);
        Assert.True(sync.Codes.IsLive(qr.PairCode));

        Assert.NotNull(books.Pairing.Pair(sync.Codes, qr.PairCode, "garden42", "iphone-1", "Hari's iPhone", out _));
        sync.RaisePaired("Hari's iPhone");
        Assert.False(vm.IsShowingCode);
        Assert.Single(vm.Devices);
        Assert.Equal("Hari's iPhone", vm.Devices[0].Name);
        Assert.Contains("not synced yet", vm.Devices[0].Detail);
    }

    [Fact]
    public void Turning_off_or_hiding_the_code_burns_it()
    {
        using Books books = Helpers.NewBooks();
        books.Pairing.SetPassword("garden42");
        var sync = new FakePhoneSync();
        var vm = new PhoneViewModel(books, sync);
        vm.TurnOnCommand.Execute(null);
        vm.ShowCodeCommand.Execute(null);
        string code = vm.CodeText;

        vm.TurnOffCommand.Execute(null);
        Assert.False(sync.IsRunning);
        Assert.False(vm.IsShowingCode);
        Assert.False(sync.Codes.IsLive(code));
        Assert.False(books.Pairing.Enabled);
    }

    [Fact]
    public void Starts_on_open_only_if_it_was_on()
    {
        using Books books = Helpers.NewBooks();
        books.Pairing.SetPassword("garden42");
        var sync = new FakePhoneSync();
        new PhoneViewModel(books, sync).StartIfEnabled();
        Assert.False(sync.IsRunning);

        books.Pairing.Enabled = true;
        new PhoneViewModel(books, sync).StartIfEnabled();
        Assert.True(sync.IsRunning);
    }

    [Fact]
    public void Removing_a_phone_unpairs_it()
    {
        using Books books = Helpers.NewBooks();
        books.Pairing.SetPassword("garden42");
        var codes = new PairingCodes();
        string token = books.Pairing.Pair(codes, codes.Create(), "garden42", "iphone-1", "iPhone", out _)!;
        var vm = new PhoneViewModel(books, new FakePhoneSync());

        vm.RemoveDeviceCommand.Execute(vm.Devices.Single());
        Assert.Empty(vm.Devices);
        Assert.Null(books.Pairing.Authenticate(token));
    }

    [Fact]
    public void Without_sync_the_page_says_so()
    {
        using Books books = Helpers.NewBooks();
        var vm = new PhoneViewModel(books, null);
        Assert.False(vm.IsAvailable);
        Assert.False(vm.IsStopped);
        Assert.Contains("not available", vm.SyncState);
    }
}

public class PhoneInboxViewModelTests
{
    [Fact]
    public void A_waiting_entry_comes_with_its_accounts_chosen()
    {
        using Books books = Helpers.NewBooks();
        PhoneHelpers.Receive(books);
        var vm = new PhoneInboxViewModel(books);

        InboxRowViewModel row = Assert.Single(vm.Waiting);
        Assert.Equal("5102", row.Account?.Code);
        Assert.Equal("1001", row.PaidFrom?.Code);
        Assert.Equal("25/11/2026", row.DateText);
        Assert.Contains("1 entry waiting", vm.Summary);
    }

    [Fact]
    public void Posting_makes_a_payment_voucher_and_tells_the_dashboard()
    {
        using Books books = Helpers.NewBooks();
        Guid uuid = PhoneHelpers.Receive(books);
        var vm = new PhoneInboxViewModel(books);
        int changed = 0;
        vm.Changed += (_, _) => changed++;

        InboxRowViewModel row = vm.Waiting.Single();
        row.Narration = "Vegetables, Saturday market";
        vm.PostCommand.Execute(row);

        Assert.False(vm.StatusIsError, vm.Status);
        Assert.Empty(vm.Waiting);
        Assert.Equal(1, changed);
        InboxHistoryRow done = Assert.Single(vm.Recent);
        Assert.StartsWith("Posted as ", done.Outcome);
        InboxItem item = books.Inbox.List().Single();
        Assert.Equal(InboxStatus.Posted, item.Status);
        Assert.Equal(uuid, item.Uuid);
        Assert.Equal(0, books.Inbox.WaitingCount);
    }

    [Fact]
    public void Posting_needs_both_accounts_and_a_date()
    {
        using Books books = Helpers.NewBooks();
        PhoneHelpers.Receive(books, account: "9999", from: "9998", mode: "upi");
        var vm = new PhoneInboxViewModel(books);
        InboxRowViewModel row = vm.Waiting.Single();
        Assert.Null(row.Account);
        Assert.Null(row.PaidFrom);

        vm.PostCommand.Execute(row);
        Assert.True(vm.StatusIsError);

        row.Account = row.Choices.First(a => a.Code == "5102");
        vm.PostCommand.Execute(row);
        Assert.True(vm.StatusIsError);

        row.PaidFrom = row.MoneyAccounts.First(a => a.Code == "1101");
        row.DateText = "31/31/2026";
        vm.PostCommand.Execute(row);
        Assert.True(vm.StatusIsError);
        Assert.Single(vm.Waiting);
    }

    [Fact]
    public void Income_offers_only_income_and_cash_or_bank_accounts()
    {
        using Books books = Helpers.NewBooks();
        PhoneHelpers.Receive(books, kind: "income", account: "4002", from: "1101", mode: "bank");
        var vm = new PhoneInboxViewModel(books);
        InboxRowViewModel row = vm.Waiting.Single();
        Assert.True(row.IsIncome);
        Assert.All(row.MoneyAccounts, a => Assert.True(a.IsCashOrBank));
        Assert.Equal("4002", row.Account?.Code);

        vm.PostCommand.Execute(row);
        Assert.False(vm.StatusIsError, vm.Status);
    }

    [Fact]
    public void Rejecting_needs_a_reason_and_can_be_undone()
    {
        using Books books = Helpers.NewBooks();
        PhoneHelpers.Receive(books);
        var vm = new PhoneInboxViewModel(books);
        InboxRowViewModel row = vm.Waiting.Single();

        vm.AskRejectCommand.Execute(row);
        Assert.True(row.IsRejecting);
        vm.ConfirmRejectCommand.Execute(row);
        Assert.True(vm.StatusIsError);
        Assert.Single(vm.Waiting);

        row.RejectReason = "Entered twice";
        vm.ConfirmRejectCommand.Execute(row);
        Assert.Empty(vm.Waiting);
        InboxHistoryRow rejected = Assert.Single(vm.Recent);
        Assert.True(rejected.IsRejected);
        Assert.Contains("Entered twice", rejected.Outcome);

        vm.RestoreCommand.Execute(rejected);
        Assert.Single(vm.Waiting);
        Assert.Empty(vm.Recent);
    }

    [Fact]
    public void The_dashboard_flags_waiting_entries()
    {
        using Books books = Helpers.NewBooks();
        PhoneHelpers.Receive(books);
        PhoneHelpers.Receive(books);
        var dashboard = new DashboardViewModel(books);
        dashboard.Refresh();
        Assert.Contains(dashboard.Attention, a => a.Title.Contains("2 entries from your phone"));
    }

    [Fact]
    public void A_new_entry_from_the_phone_refreshes_the_inbox()
    {
        using Books books = Helpers.NewBooks();
        var sync = new FakePhoneSync();
        var main = new MainViewModel(books, null, sync);
        Assert.Empty(main.PhoneInbox.Waiting);
        Guid uuid = PhoneHelpers.Receive(books);
        sync.RaiseEntry(uuid);
        Assert.Single(main.PhoneInbox.Waiting);
        Assert.Contains(main.NavPages, p => p == main.PhoneInbox);
        Assert.Contains(main.NavPages, p => p == main.Phone);
    }
}
