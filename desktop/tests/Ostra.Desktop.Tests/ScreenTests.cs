using Avalonia.Controls;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Ostra.Core;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;
using Ostra.Core.Sync;
using Ostra.ViewModels;

[assembly: AvaloniaTestApplication(typeof(Ostra.Desktop.Tests.TestApp))]

namespace Ostra.Desktop.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}

/// <summary>
/// Opens every screen in a real (headless) window with sample data. Fails if a view throws.
/// Set OSTRA_SCREENSHOTS to a folder to save a PNG of each screen.
/// </summary>
public class ScreenTests
{
    [AvaloniaFact]
    public void Every_screen_renders()
    {
        using Books books = Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));
        long Id(string code) => books.Accounts.FindAccountByCode(code)!.Id;
        var fy = new FiscalYear(2026);
        books.Openings.Set(Id("1001"), fy, Money.FromRupees(5000), Side.Dr);
        books.Openings.Set(Id("1101"), fy, Money.FromRupees(245000), Side.Dr);
        books.Openings.Set(Id("2001"), fy, Money.FromRupees(180000), Side.Cr);
        books.Openings.Post(fy);
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 1), "Pension, November",
            DraftLine.Dr(Id("1101"), Money.FromRupees(42000), PaymentMode.Bank), DraftLine.Cr(Id("4002"), Money.FromRupees(42000))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 22), "Saturday market and electricity bill",
            DraftLine.Dr(Id("5102"), Money.FromRupees(450)),
            DraftLine.Dr(Id("5201"), Money.FromRupees(1830)),
            DraftLine.Cr(Id("1001"), Money.FromRupees(450), PaymentMode.Cash),
            DraftLine.Cr(Id("1101"), Money.FromRupees(1830), PaymentMode.Upi)));

        foreach ((int m, int income, int groceries, int power) in new[] { (4, 42000, 5200, 1500), (5, 42000, 4800, 1700), (6, 42000, 5600, 1900), (7, 44000, 5100, 2100), (8, 44000, 4900, 1800), (9, 44000, 5300, 1600), (10, 44000, 5000, 1750) })
        {
            books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, m, 1), "Pension",
                DraftLine.Dr(Id("1101"), Money.FromRupees(income), PaymentMode.Bank), DraftLine.Cr(Id("4002"), Money.FromRupees(income))));
            books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, m, 12), "Groceries and electricity",
                DraftLine.Dr(Id("5102"), Money.FromRupees(groceries)), DraftLine.Dr(Id("5201"), Money.FromRupees(power)),
                DraftLine.Cr(Id("1101"), Money.FromRupees(groceries + power), PaymentMode.Upi)));
        }

        var loan = books.Trackers.SaveLoan(null, "Home loan", "SBI", Money.FromRupees(2500000), Money.FromRupees(21500), 850, Frequency.Monthly,
            new DateOnly(2026, 6, 5), new DateOnly(2046, 5, 5), Id("2001"), string.Empty);
        for (int i = 0; i < 6; i++)
        {
            books.Trackers.RecordLoanPayment(loan.Id, new DateOnly(2026, 6 + i, 5));
        }

        books.Trackers.SaveRecurring(null, "Electricity", false, Money.FromRupees(1800), Frequency.Monthly, new DateOnly(2026, 11, 28), null, Id("5201"), string.Empty);
        books.Trackers.SaveReminder(null, "Renew car insurance", new DateOnly(2026, 11, 30), Money.FromRupees(14200), "Insurance", string.Empty);
        var card = books.Trackers.SaveCard(null, "HDFC Regalia", 15, 5, Money.FromRupees(300000), Id("2101"), string.Empty);
        books.Trackers.AddStatement(card.Id, new DateOnly(2026, 11, 15), new DateOnly(2026, 12, 5), Money.FromRupees(24310), Money.FromRupees(1220));
        books.Budgets.Set(fy, Id("5102"), null, null, Money.FromRupees(60000));
        books.Budgets.Set(fy, Id("5201"), null, null, Money.FromRupees(20000));
        books.Budgets.Set(fy, Id("5201"), null, 11, Money.FromRupees(1900));

        // A paired phone with one spend waiting, and phone sync on with the pairing code shown.
        books.Pairing.SetPassword("garden42");
        var codes = new PairingCodes();
        books.Pairing.Pair(codes, codes.Create(), "garden42", "iphone-1", "Hari's iPhone", out _);
        string phoneJson = "{\"created_at\":\"2026-11-26T09:30:00Z\",\"device_id\":\"iphone-1\",\"kind\":\"expense\"," +
            "\"payload\":{\"account_code\":\"5102\",\"amount_paise\":45000,\"date\":\"2026-11-25\",\"narration\":\"Vegetables\"," +
            "\"paid_from_code\":\"1001\",\"payment_mode\":\"cash\",\"ref\":\"\"},\"schema_version\":1,\"uuid\":\"" + Guid.NewGuid() + "\"}";
        Assert.True(PhoneEntry.TryParse(phoneJson, out PhoneEntry? phoneEntry, out _));
        books.Inbox.Receive(phoneEntry!, "iphone-1", phoneJson);
        var sync = new ScreenSync();

        var vm = new MainViewModel(books, null, sync);
        vm.Phone.TurnOnCommand.Execute(null);
        vm.Phone.ShowCodeCommand.Execute(null);
        Assert.True(vm.Phone.IsShowingCode, vm.Phone.Status);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();

        // Show the entry screen part-filled and unbalanced, as a person would see it mid-typing.
        vm.Entry.Refresh();
        vm.Entry.Narration = "Medicines";
        vm.Entry.Lines[0].Account = vm.Entry.Accounts.Single(a => a.Code == "5401");
        vm.Entry.Lines[0].AmountText = "1,240";
        vm.Entry.Lines[1].Account = vm.Entry.Accounts.Single(a => a.Code == "5102");
        vm.Entry.Lines[1].AmountText = "12x";

        string? dir = Environment.GetEnvironmentVariable("OSTRA_SCREENSHOTS");
        foreach (PageViewModel page in vm.Pages)
        {
            vm.SelectedPage = page;
            if (page is VoucherListViewModel list)
            {
                list.Selected = list.Rows.FirstOrDefault();
            }

            Dispatcher.UIThread.RunJobs();
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (dir is not null)
            {
                Directory.CreateDirectory(dir);
                frame!.Save(Path.Combine(dir, page.Title.Replace(' ', '-').ToLowerInvariant() + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }

        vm.SelectedPage = vm.Accounts;
        vm.Accounts.Selected = vm.Accounts.Rows.First(r => r.Code == "1001");
        Save("accounts-edit");
        vm.Accounts.ToggleActiveCommand.Execute(null);
        Save("accounts-confirm");
        vm.Accounts.Selected = null;

        // Command palette (Ctrl+K), then the dark variant of the main screens.
        void Save(string name)
        {
            Dispatcher.UIThread.RunJobs();
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (dir is not null)
            {
                frame!.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        }

        vm.SelectedPage = vm.VoucherList;
        vm.Palette.Open();
        Save("palette");
        vm.Palette.Close();

        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        foreach (PageViewModel page in new PageViewModel[] { vm.Dashboard, vm.VoucherList, vm.Reports, vm.Planner, vm.Budgets, vm.PhoneInbox, vm.Accounts, vm.Groups, vm.Openings, vm.YearEnd, vm.Phone, vm.Backup })
        {
            vm.SelectedPage = page;
            Save(page.Title.Replace(' ', '-').ToLowerInvariant() + "-dark");
        }

        vm.SelectedPage = vm.Accounts;
        vm.Accounts.Selected = vm.Accounts.Rows.First(r => r.Code == "1001");
        Save("accounts-edit-dark");
        vm.Accounts.ToggleActiveCommand.Execute(null);
        Save("accounts-confirm-dark");

        vm.SelectedPage = vm.Entry;
        Save("new-voucher-dark");
        vm.Palette.Open();
        Save("palette-dark");
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;

        window.Close();
    }

    /// <summary>F7: a whole voucher can be keyed without the mouse.</summary>
    [AvaloniaFact]
    public void Voucher_entry_is_keyboard_only()
    {
        using Books books = Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));
        // A paired phone with one spend waiting, and phone sync on with the pairing code shown.
        books.Pairing.SetPassword("garden42");
        var codes = new PairingCodes();
        books.Pairing.Pair(codes, codes.Create(), "garden42", "iphone-1", "Hari's iPhone", out _);
        string phoneJson = "{\"created_at\":\"2026-11-26T09:30:00Z\",\"device_id\":\"iphone-1\",\"kind\":\"expense\"," +
            "\"payload\":{\"account_code\":\"5102\",\"amount_paise\":45000,\"date\":\"2026-11-25\",\"narration\":\"Vegetables\"," +
            "\"paid_from_code\":\"1001\",\"payment_mode\":\"cash\",\"ref\":\"\"},\"schema_version\":1,\"uuid\":\"" + Guid.NewGuid() + "\"}";
        Assert.True(PhoneEntry.TryParse(phoneJson, out PhoneEntry? phoneEntry, out _));
        books.Inbox.Receive(phoneEntry!, "iphone-1", phoneJson);
        var sync = new ScreenSync();

        var vm = new MainViewModel(books, null, sync);
        vm.Phone.TurnOnCommand.Execute(null);
        vm.Phone.ShowCodeCommand.Execute(null);
        Assert.True(vm.Phone.IsShowingCode, vm.Phone.Status);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        vm.SelectedPage = vm.Entry;
        vm.Entry.Lines[0].Account = vm.Entry.Accounts.Single(a => a.Code == "5102");
        vm.Entry.Lines[0].AmountText = "450";
        Dispatcher.UIThread.RunJobs();

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Entry.IsConfirming);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.Entry.IsConfirming);

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Entry.IsConfirming);
        vm.Entry.ConfirmPostCommand.Execute(null);
        Assert.Single(books.Vouchers.List(new VoucherFilter()));
        Dispatcher.UIThread.RunJobs();

        // N1: focus is back on the form, so a second voucher can be posted without touching the mouse.
        vm.Entry.Lines[0].Account = vm.Entry.Accounts.Single(a => a.Code == "5102");
        vm.Entry.Lines[0].AmountText = "20";
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Entry.IsConfirming);
        window.Close();
    }

    [Theory]
    [InlineData(0, "₹0")]
    [InlineData(500, "₹500")]
    [InlineData(12000, "₹12k")]
    [InlineData(150000, "₹1.5L")]
    [InlineData(20000000, "₹2Cr")]
    [InlineData(-2500, "-₹2.5k")]
    public void Chart_axis_labels_use_the_indian_short_form(double value, string expected)
    {
        Assert.Equal(expected, Ostra.Desktop.Views.DashboardView.Short(value));
    }

    /// <summary>The mono font key resolves to the bundled Geist Mono, not a system fallback.</summary>
    [AvaloniaFact]
    public void Mono_font_is_the_bundled_geist_mono()
    {
        Assert.True(Avalonia.Application.Current!.TryFindResource("MonoFont", out object? found0));
        var family = (Avalonia.Media.FontFamily)found0!;
        bool found = Avalonia.Media.FontManager.Current.TryGetGlyphTypeface(new Avalonia.Media.Typeface(family), out var glyphs);
        Assert.True(found);
        Assert.Equal("Geist Mono", glyphs!.FamilyName);
        Assert.True(Avalonia.Media.FontManager.Current.TryGetGlyphTypeface(new Avalonia.Media.Typeface(family, weight: Avalonia.Media.FontWeight.SemiBold), out var semi));
        Assert.StartsWith("Geist Mono", semi!.FamilyName, StringComparison.Ordinal);
    }
}

/// <summary>Phone sync for screenshots: reports itself on at a fixed address without opening a port.</summary>
internal sealed class ScreenSync : IPhoneSync
{
    public bool IsRunning { get; private set; }

    public string? Problem => null;

    public int Port => 47823;

    public string CertificatePin => "3f9a1c0e7b2d4a6f8e1c3b5d7f9a2c4e6b8d0f1a3c5e7b9d2f4a6c8e0b1d3f5a";

    public bool IsAdvertised => false;

    public PairingCodes Codes { get; } = new();

    public IReadOnlyList<string> Addresses() => new[] { "192.168.1.20" };

    public bool Start() => IsRunning = true;

    public void Stop() => IsRunning = false;

    public event Action<Guid>? EntryReceived { add { } remove { } }

    public event Action<string>? DevicePaired { add { } remove { } }
}
