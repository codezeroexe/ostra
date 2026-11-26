using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Varavu.Core;
using Varavu.Core.Data;
using Varavu.Core.Domain;
using Varavu.ViewModels;

[assembly: AvaloniaTestApplication(typeof(Varavu.Desktop.Tests.TestApp))]

namespace Varavu.Desktop.Tests;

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
/// Set VARAVU_SCREENSHOTS to a folder to save a PNG of each screen.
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
        books.Vouchers.Post(VoucherDraft.New(VoucherType.RCT, new DateOnly(2026, 11, 1), "Pension, November",
            DraftLine.Dr(Id("1101"), Money.FromRupees(42000), PaymentMode.Bank), DraftLine.Cr(Id("4002"), Money.FromRupees(42000))));
        books.Vouchers.Post(VoucherDraft.New(VoucherType.PMT, new DateOnly(2026, 11, 22), "Saturday market and electricity bill",
            DraftLine.Dr(Id("5102"), Money.FromRupees(450)),
            DraftLine.Dr(Id("5201"), Money.FromRupees(1830)),
            DraftLine.Cr(Id("1001"), Money.FromRupees(450), PaymentMode.Cash),
            DraftLine.Cr(Id("1101"), Money.FromRupees(1830), PaymentMode.Upi)));

        var vm = new MainViewModel(books);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
        window.Show();

        // Show the entry screen part-filled and unbalanced, as a person would see it mid-typing.
        vm.Entry.Refresh();
        vm.Entry.Narration = "Medicines";
        vm.Entry.Lines[0].Account = vm.Entry.Accounts.Single(a => a.Code == "5401");
        vm.Entry.Lines[0].DebitText = "1,240";
        vm.Entry.Lines[1].Account = vm.Entry.Accounts.Single(a => a.Code == "1001");
        vm.Entry.Lines[1].CreditText = "1,000";

        string? dir = Environment.GetEnvironmentVariable("VARAVU_SCREENSHOTS");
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

        window.Close();
    }
}
