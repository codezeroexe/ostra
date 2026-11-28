using Ostra.Core;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using Xunit;

namespace Ostra.ViewModels.Tests;

public class PhoneViewModelTests
{
    private sealed class Server : IPhoneServer
    {
        public bool IsListening { get; private set; }

        public int Port => 47615;

        public string Fingerprint => "ab";

        public IReadOnlyList<string> Hosts => ["192.168.1.5"];

        public void Start() => IsListening = true;
    }

    private static Books Open() => Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 28, 6, 0, 0, DateTimeKind.Utc)));

    private static void Send(Books books, string account = "5102", string kind = "expense") =>
        books.Inbox.Receive("d1", $$$"""{"schema_version":1,"uuid":"{{{Guid.NewGuid()}}}","kind":"{{{kind}}}","payload":{"date":"2026-11-27","amount_paise":64000,"account_code":"{{{account}}}","paid_from_code":"1001","narration":"Vegetables"}}""");

    [Fact]
    public void An_arriving_entry_shows_with_a_count_and_posts_from_the_form()
    {
        using Books books = Open();
        var vm = new MainViewModel(books);
        Assert.Contains(vm.PhoneInbox, vm.NavPages);

        Send(books);

        Assert.Equal("1", vm.PhoneInbox.Badge);
        Assert.Equal("Vegetables", vm.PhoneInbox.Rows[0].Title);
        Assert.False(vm.PhoneInbox.Rows[0].IsProblem);
        Assert.Equal("640.00", vm.PhoneInbox.AmountText);

        // Typing survives another entry arriving.
        vm.PhoneInbox.Narration = "Vegetables, market";
        Send(books);
        Assert.Equal("Vegetables, market", vm.PhoneInbox.Narration);

        vm.PhoneInbox.PostCommand.Execute(null);
        if (vm.PhoneInbox.HasWarnings)
        {
            vm.PhoneInbox.PostCommand.Execute(null);
        }

        Voucher posted = Assert.Single(books.Vouchers.List(new VoucherFilter()));
        Assert.Equal("Vegetables, market", posted.Narration);
        Assert.Equal("1", vm.PhoneInbox.Badge);
    }

    [Fact]
    public void A_bad_account_is_named_and_rejecting_needs_a_reason()
    {
        using Books books = Open();
        var vm = new PhoneInboxViewModel(books);
        Send(books, account: "5999");

        Assert.True(vm.Rows[0].IsProblem);
        Assert.Contains("account 5999 does not exist", vm.Rows[0].Detail);
        vm.PostCommand.Execute(null);
        Assert.True(vm.StatusIsError);

        vm.AskRejectCommand.Execute(null);
        vm.RejectCommand.Execute(null);
        Assert.True(vm.StatusIsError);
        Assert.True(vm.HasRows);

        vm.RejectReason = "Entered twice";
        vm.RejectCommand.Execute(null);
        Assert.False(vm.HasRows);
        Assert.Equal(string.Empty, vm.Badge);
    }

    [Fact]
    public void A_code_appears_only_once_a_password_is_set()
    {
        using Books books = Open();
        var vm = new MainViewModel(books);
        var server = new Server();
        vm.UsePhoneServer(server);
        Assert.False(server.IsListening);

        vm.OpenConnectPhoneCommand.Execute(null);
        Assert.Null(vm.ConnectPhone.QrPng);
        Assert.False(vm.ConnectPhone.NewCodeCommand.CanExecute(null));
        Assert.False(server.IsListening);
        Assert.Same(vm.PhoneInbox, vm.NavSelection);

        vm.ConnectPhone.Password = "family-wifi";
        vm.ConnectPhone.SetPasswordCommand.Execute(null);
        Assert.True(server.IsListening);
        Assert.NotNull(vm.ConnectPhone.QrPng);
        Assert.StartsWith("Works once and expires in 5:00.", vm.ConnectPhone.CodeText);
        Assert.Contains("\"cert_sha256\":\"ab\"", vm.ConnectPhone.Payload);

        PairCode code = books.Phones.CurrentCode!;
        Assert.Equal(200, books.Phones.Pair(code.Code, "family-wifi", "d1", "Pixel").Status);
        vm.ConnectPhone.Tick();
        Assert.Null(vm.ConnectPhone.QrPng);
        Assert.Equal("Pixel", Assert.Single(vm.ConnectPhone.Devices).Name);

        vm.ConnectPhone.RemoveCommand.Execute(vm.ConnectPhone.Devices[0].Id);
        Assert.False(vm.ConnectPhone.HasDevices);
    }
}
