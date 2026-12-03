using Avalonia.VisualTree;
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
        var insurance = books.Trackers.SaveReminder(null, "Renew car insurance", new DateOnly(2026, 11, 28), Money.FromRupees(13800), "Insurance", string.Empty);
        var card = books.Trackers.SaveCard(null, "HDFC Regalia", 15, 5, Money.FromRupees(300000), Id("2101"), string.Empty);
        books.Trackers.AddStatement(card.Id, new DateOnly(2026, 11, 15), new DateOnly(2026, 12, 5), Money.FromRupees(24310), Money.FromRupees(1220));
        books.Budgets.Set(fy, Id("5102"), null, null, Money.FromRupees(60000));
        books.Budgets.Set(fy, Id("5201"), null, null, Money.FromRupees(20000));
        books.Budgets.Set(fy, Id("5201"), null, 11, Money.FromRupees(1900));
        books.Trackers.SaveReminder(insurance.Id, "Renew car insurance", new DateOnly(2026, 11, 30), Money.FromRupees(14200), "Insurance", string.Empty);

        var vm = new MainViewModel(books);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        // The app starts dark; these captures are the light set until said otherwise.
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;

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

        // Every report at the smallest window, and a row opened from the keyboard.
        var reports = (ReportsViewModel)vm.Pages.Single(p => p.Title == "Reports");
        vm.SelectedPage = reports;
        window.Width = 1090;
        window.Height = 600;
        string[] tabs = { "trial", "ledger", "income", "assets", "enquiry" };
        for (int i = 0; i < tabs.Length; i++)
        {
            reports.Kind = reports.Kinds[i];
            if (tabs[i] == "enquiry")
            {
                foreach (var a in reports.EnquiryAccounts.Take(8))
                {
                    a.IsSelected = true;
                }
            }

            if (dir is not null)
            {
                Dispatcher.UIThread.RunJobs();
                var shot = window.CaptureRenderedFrame()!;
                shot.Save(Path.Combine(dir, $"small-reports-{tabs[i]}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                DarkShot.Save(window, Path.Combine(dir, $"small-reports-{tabs[i]}-dark.png"));
            }
        }

        reports.Kind = reports.Kinds[0];
        Dispatcher.UIThread.RunJobs();
        Border row = window.GetVisualDescendants().OfType<Border>().First(b => b.Focusable && b.IsEffectivelyVisible);
        Assert.True(row.Focus(Avalonia.Input.NavigationMethod.Tab));
        Dispatcher.UIThread.RunJobs();
        if (dir is not null)
        {
            window.CaptureRenderedFrame()!.Save(Path.Combine(dir, "small-reports-focus.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }

        row.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        Assert.Equal(ReportKind.Ledger, reports.Kind.Value);
        reports.Kind = reports.Kinds[0];
        window.Width = 1280;
        window.Height = 800;

        vm.SelectedPage = vm.Accounts;
        vm.Accounts.Selected = vm.Accounts.Rows.First(r => r.Code == "1001");
        Save("accounts-edit");
        vm.Accounts.ToggleActiveCommand.Execute(null);
        Save("accounts-confirm");
        vm.Accounts.Selected = null;
        vm.Accounts.OpenAddCommand.Execute(null);
        Save("accounts-add");
        vm.Accounts.ClosePanelCommand.Execute(null);

        vm.SelectedPage = vm.VoucherList;
        vm.VoucherList.Selected = vm.VoucherList.Rows.First();
        vm.VoucherList.AskVoidCommand.Execute(null);
        Save("entries-cancel");
        vm.VoucherList.CancelVoidCommand.Execute(null);

        vm.SelectedPage = vm.Planner;
        vm.Planner.OpenPayCommand.Execute(vm.Planner.Rows.First(r => r.CanEntry));
        Save("bills-pay");
        vm.Planner.ClosePayCommand.Execute(null);
        vm.Planner.SelectedSection = vm.Planner.Sections[2];
        vm.Planner.OpenAddCommand.Execute(null);
        Save("bills-add-loan");
        vm.Planner.SelectedSection = vm.Planner.Sections[0];

        vm.SelectedPage = vm.Groups;
        vm.Groups.OpenAddCommand.Execute(null);
        Save("categories-add");
        vm.Groups.ClosePanelCommand.Execute(null);

        vm.SelectedPage = vm.Budgets;
        vm.Budgets.OpenAddCommand.Execute(null);
        Save("budgets-add");
        vm.Budgets.ClosePanelCommand.Execute(null);

        // PIN lock page without and with a PIN, then the lock screen after a wrong PIN, in both themes.
        void SavePin(string suffix)
        {
            vm.SelectedPage = vm.PinPage;
            Save("pin-off" + suffix);
            vm.PinPage.NewPin = vm.PinPage.RepeatPin = "4821";
            vm.PinPage.SaveCommand.Execute(null);
            Save("pin-on" + suffix);
            vm.LockCommand.Execute(null);
            vm.UnlockPin = "1111";
            vm.UnlockCommand.Execute(null);
            Assert.True(vm.IsLocked);
            // Let the lock screen's fade-in finish before the capture.
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(300);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            Save("lock" + suffix);
            vm.UnlockPin = "4821";
            vm.UnlockCommand.Execute(null);
            Assert.False(vm.IsLocked);
            books.Pin.Remove("4821");
            vm.PinPage.Refresh();
            vm.HasPin = false;
        }

        // Phone inbox and Connect a phone, with a stand-in for the network listener.
        void SavePhone(string suffix)
        {
            vm.SelectedPage = vm.PhoneInbox;
            Save("phone-inbox" + suffix);
            vm.OpenConnectPhoneCommand.Execute(null);
            Save("phone-connect" + suffix);
        }

        // Command palette (Ctrl+K), then the dark variant of the main screens.
        void Save(string name)
        {
            Dispatcher.UIThread.RunJobs();
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (dir is not null)
            {
                frame!.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                DarkShot.Save(window, Path.Combine(dir, name + "-dark.png"));
            }
        }

        // Every section of Bills and reminders, in both themes.
        void SaveSections(string suffix)
        {
            vm.SelectedPage = vm.Planner;
            foreach (var section in vm.Planner.Sections.Skip(1))
            {
                vm.Planner.SelectedSection = section;
                Save("bills-" + section.Value.ToString().ToLowerInvariant() + suffix);
            }

            vm.Planner.SelectedSection = vm.Planner.Sections[0];
        }

        // Excel import with a sheet loaded: ready, merged, bad and already imported rows.
        DirectoryInfo temp = Directory.CreateTempSubdirectory("ostra-screens-");
        string sheet = Path.Combine(temp.FullName, "november-expenses.xlsx");
        books.Import.WriteTemplate(sheet);
        void Fill(params object[][] rows)
        {
            using var book = new ClosedXML.Excel.XLWorkbook(sheet);
            for (int r = 0; r < rows.Length; r++)
            {
                for (int c = 0; c < rows[r].Length; c++)
                {
                    book.Worksheet(1).Cell(r + 2, c + 1).Value = ClosedXML.Excel.XLCellValue.FromObject(rows[r][c]);
                }
            }

            book.Save();
        }

        object[] rent = { "01/11/2026", "Money out", "5102", "1101", 12000, "Bank", "R-11", "Rent" };
        Fill(rent);
        vm.Import.Load(sheet);
        vm.Import.PostCommand.Execute(null);
        Fill(
            rent,
            new object[] { "02/11/2026", "Money out", "5102", "1101", 3450, "UPI", "", "Groceries" },
            new object[] { "07/11/2026", "Money out", "5999", "1001", 500, "Cash", "", "Auto fare" },
            new object[] { "08/11/2026", "Money out", "5102", "1001", 820, "Cash", "M-4", "Market" },
            new object[] { "08/11/2026", "Money out", "5201", "1001", 260, "Cash", "M-4", "Market" },
            new object[] { "31/11/2026", "Money out", "5102", "1101", 150, "UPI", "", "Milk" });
        vm.Import.Load(sheet);
        temp.Delete(recursive: true);

        void SaveImport(string suffix)
        {
            vm.SelectedPage = vm.VoucherList;
            Save("entries-import-button" + suffix);
            vm.OpenImportCommand.Execute(null);
            Save("import" + suffix);
        }

        SaveImport(string.Empty);
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        SaveImport("-dark");
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;

        SaveSections(string.Empty);
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        SaveSections("-dark");
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;

        vm.UsePhoneServer(new StandInServer());
        SavePhone("-off");
        books.Phones.SetPassword("family-wifi");
        vm.UsePhoneServer(new StandInServer());
        books.Phones.Pair(books.Phones.NewCode().Code, "family-wifi", "pixel", "Android phone");
        int sent = 0;
        void Send(string date, long paise, string account, string narration) => books.Inbox.Receive("pixel",
            $$$"""{"schema_version":1,"uuid":"6f1c2a9e-3b7d-4e1a-9c55-0d2f8e7a1b3{{{sent++}}}","kind":"expense","payload":{"date":"{{{date}}}","amount_paise":{{{paise}}},"account_code":"{{{account}}}","paid_from_code":"1101","payment_mode":"upi","narration":"{{{narration}}}"}}""");
        Send("2026-11-26", 64000, "5102", "Vegetables");
        Send("2026-11-25", 150000, "5201", "Electricity");
        Send("2026-11-24", 200000, "5999", "Tuition");
        SavePhone(string.Empty);
        Assert.NotNull(vm.ConnectPhone.QrPng);
        Assert.Equal("3", vm.PhoneInbox.Badge);
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        SavePhone("-dark");
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        SavePin(string.Empty);
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        SavePin("-dark");
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        vm.SelectedPage = vm.VoucherList;
        vm.Palette.Open();
        Save("palette");
        vm.Palette.Close();

        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        foreach (PageViewModel page in new PageViewModel[] { vm.Dashboard, vm.VoucherList, vm.Reports, vm.Planner, vm.Budgets, vm.Accounts, vm.Groups, vm.Openings, vm.YearEnd, vm.Audit, vm.Backup })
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
        vm.Palette.Close();

        // The hints, in both themes, then Settings at the smallest window.
        void SaveHints(string suffix)
        {
            vm.ShowHintsCommand.Execute(null);
            foreach (string name in new[] { "hint-new", "hint-entries", "hint-phone", "hint-reports", "hint-bills", "hint-budgets", "hint-theme", "hint-settings" })
            {
                // Let the spotlight finish sliding before the capture.
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(320);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                Save(name + suffix);
                vm.NextHintCommand.Execute(null);
            }

            Assert.False(vm.IsHinting);
        }

        SaveHints("-dark");
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        SaveHints(string.Empty);
        window.Width = 1090;
        window.Height = 600;
        foreach (PageViewModel page in vm.BookPages.Concat(vm.SafetySettings))
        {
            vm.SelectedPage = page;
            Save("small-" + page.Title.Replace(' ', '-').ToLowerInvariant());
        }

        vm.SelectedPage = vm.Entry;
        Save("small-new-entry");
        vm.Entry.Lines[0].Account = vm.Entry.Accounts.Single(x => x.Code == "5102");
        vm.Entry.Lines[0].AmountText = "450";
        vm.Entry.AddLineCommand.Execute(null);
        vm.Entry.Lines[1].Account = vm.Entry.Accounts.Single(x => x.Code == "5201");
        vm.Entry.Lines[1].AmountText = "18x";
        Save("small-new-entry-error");
        vm.Entry.Lines[1].AmountText = "1830";
        vm.Entry.AskPostCommand.Execute(null);
        Save("small-new-entry-confirm");

        window.Close();
    }

    /// <summary>Close the year with a finished year: the result, the confirmation and the closed state.</summary>
    [AvaloniaFact]
    public void Close_the_year_renders_each_step()
    {
        using Books books = Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));
        long Id(string code) => books.Accounts.FindAccountByCode(code)!.Id;
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2025, 6, 1), "Pension",
            DraftLine.Dr(Id("1101"), Money.FromRupees(480000), PaymentMode.Bank), DraftLine.Cr(Id("4002"), Money.FromRupees(480000))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2025, 9, 1), "Household",
            DraftLine.Dr(Id("5102"), Money.FromRupees(210000)), DraftLine.Cr(Id("1101"), Money.FromRupees(210000), PaymentMode.Upi)));
        var vm = new MainViewModel(books);
        var window = new MainWindow { DataContext = vm, Width = 1090, Height = 600 };
        window.Show();
        vm.SelectedPage = vm.YearEnd;
        Assert.True(vm.YearEnd.CanClose);

        string? dir = Environment.GetEnvironmentVariable("OSTRA_SCREENSHOTS");
        void Save(string name)
        {
            Dispatcher.UIThread.RunJobs();
            var frame = window.CaptureRenderedFrame();
            if (dir is not null)
            {
                Directory.CreateDirectory(dir);
                frame!.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                DarkShot.Save(window, Path.Combine(dir, name + "-dark.png"));
            }
        }

        Save("year-open");
        vm.YearEnd.AskCloseCommand.Execute(null);
        Thread.Sleep(320);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        for (int i = 0; i < 5; i++)
        {
            Thread.Sleep(100);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(10);
            Dispatcher.UIThread.RunJobs();
        }

        Save("year-confirm");
        var hit = window.InputHitTest(new Avalonia.Point(40, 200)) as Control;
        Assert.True(hit?.Classes.Contains("dim"), hit?.ToString());
        vm.YearEnd.ConfirmActionCommand.Execute(null);
        Assert.True(vm.YearEnd.IsClosed);
        Save("year-closed");

        // Starting balances for the next year are carried forward, with the way back to this screen.
        vm.SelectedPage = vm.Openings;
        Assert.True(vm.Openings.IsCarriedForward);
        Save("year-carried-forward");
        Assert.Equal("₹2,70,000.00", vm.Openings.DebitTotal);
        // A row's drop-down menu dims the window too.
        vm.SelectedPage = vm.Accounts;
        Dispatcher.UIThread.RunJobs();
        var more = window.GetVisualDescendants().OfType<Button>().First(b => b.Flyout is MenuFlyout && b.IsEffectivelyVisible);
        var dim = window.FindControl<Border>("MenuDim")!;
        more.Flyout!.ShowAt(more);
        Dispatcher.UIThread.RunJobs();
        Assert.True(dim.IsVisible);
        Save("accounts-menu");
        more.Flyout.Hide();
        Assert.False(dim.IsVisible);

        var years = window.FindControl<ComboBox>("YearBox")!;
        years.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        Save("year-picker");
        years.IsDropDownOpen = false;
        vm.SelectedYear = vm.BookYears.Last();
        vm.SelectedPage = vm.Dashboard;
        Dispatcher.UIThread.RunJobs();
        Save("year-past-dashboard");

        window.Close();
    }

    /// <summary>F7: a whole voucher can be keyed without the mouse.</summary>
    [AvaloniaFact]
    public void Voucher_entry_is_keyboard_only()
    {
        using Books books = Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));
        var vm = new MainViewModel(books);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();
        vm.SelectedPage = vm.Entry;
        vm.Entry.Lines[0].Account = vm.Entry.Accounts.Single(a => a.Code == "5102");
        vm.Entry.Lines[0].AmountText = "450";
        Dispatcher.UIThread.RunJobs();

        // Tab from the last top field goes into line 1, and Enter on a filled amount goes on to the note.
        var view = window.GetVisualDescendants().OfType<Ostra.Desktop.Views.VoucherEntryView>().Single();
        view.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(t) == "Cheque number, UTR or UPI reference").Focus();
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var focused = (Control)window.FocusManager!.GetFocusedElement()!;
        Assert.True(focused.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c.Classes.Contains("line-account")), focused.ToString());
        view.GetVisualDescendants().OfType<TextBox>().First(t => (string?)t.Tag == "last" && t.IsEffectivelyVisible).Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("NarrationBox", ((Control)window.FocusManager!.GetFocusedElement()!).Name);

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
    public void Window_has_the_ostra_icon()
    {
        Assert.NotNull(new MainWindow().Icon);
    }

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

internal sealed class StandInServer : IPhoneServer
{
    public bool IsListening { get; private set; }

    public int Port => 47615;

    public string Fingerprint => new('a', 64);

    public IReadOnlyList<string> Hosts => ["192.168.1.5"];

    public void Start() => IsListening = true;
}
