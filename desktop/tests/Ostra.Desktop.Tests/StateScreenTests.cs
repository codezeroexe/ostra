using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ostra.Core;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.ViewModels;
using Xunit;

namespace Ostra.Desktop.Tests;

/// <summary>The empty, error and waiting states. Set OSTRA_SCREENSHOTS to a folder to save a PNG of each.</summary>
public class StateScreenTests
{
    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("OSTRA_SCREENSHOTS") is { } dir)
        {
            Directory.CreateDirectory(dir);
            frame!.Save(Path.Combine(dir, "state-" + name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            DarkShot.Save(window, Path.Combine(dir, "state-" + name + "-dark.png"));
        }
    }

    private sealed class DeadServer : IPhoneServer
    {
        public bool IsListening { get; set; }
        public int Port => 0;
        public string Fingerprint => string.Empty;
        public IReadOnlyList<string> Hosts => [];
        public void Start() => throw new InvalidOperationException("port in use");
    }

    [Fact]
    public void Impossible_dates_are_named_and_other_typos_are_not()
    {
        Assert.Equal("There is no 31 February. Use dd/mm/yyyy.", DateMistakes.For("31/02/2026"));
        Assert.Equal("That is not a date. Use dd/mm/yyyy.", DateMistakes.For("31/12/20x6"));
    }

    [AvaloniaFact]
    public void New_books_show_an_empty_state_on_every_screen_and_errors_show_a_box()
    {
        using Books books = Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));
        var vm = new MainViewModel(books);
        var window = new MainWindow { DataContext = vm, Width = 1090, Height = 600 };
        window.Show();
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;

        foreach (PageViewModel page in vm.Pages)
        {
            vm.SelectedPage = page;
            Assert.False(page.LoadFailed, page.Title);
            Shot(window, page.Title.Replace(' ', '-').ToLowerInvariant());
        }

        vm.SelectedPage = vm.Dashboard;
        Assert.True(vm.Dashboard.IsFirstRun);
        vm.BookYears.Add(new FiscalYear(2023)); // empty books list only this year
        vm.SelectedYear = new FiscalYear(2023);
        Assert.True(vm.Dashboard.IsEmptyYear);
        Shot(window, "past-year");
        vm.GoToThisYearCommand.Execute(null);
        Assert.True(vm.Dashboard.IsFirstRun);

        vm.SelectedPage = vm.VoucherList;
        vm.VoucherList.Search = "electricity";
        Assert.True(vm.VoucherList.ShowsClearFilters);
        Shot(window, "entries-no-match");
        vm.VoucherList.ClearFiltersCommand.Execute(null);
        Assert.True(vm.VoucherList.ShowsFirstEntry);

        vm.SelectedPage = vm.Backup;
        string junk = Path.GetTempFileName();
        File.WriteAllText(junk, "not a database");
        vm.Backup.RestorePath = junk;
        vm.Backup.AskRestoreCommand.Execute(null);
        Assert.Equal("This is not an Ostra backup", vm.Backup.Problem?.Title);
        Shot(window, "wrong-backup");

        vm.SelectedPage = vm.Import;
        vm.Import.Load(junk);
        Assert.Equal("This file could not be read", vm.Import.Problem?.Title);
        Shot(window, "unreadable-file");

        // A damaged books file throws, so the app can show its start-up screen instead of closing.
        Assert.ThrowsAny<Exception>(() => Books.Open(junk));
        var startup = new StartupWindow(junk, () => null);
        startup.Show();
        Shot(startup, "damaged-books");
        startup.Close();

        vm.SelectedPage = vm.Entry;
        vm.Entry.DateText = "31/02/2026";
        var date = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "DateBox");
        date.Focus();
        window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "NarrationBox").Focus();
        Shot(window, "bad-date");
        vm.CloseEntryCommand.Execute(null);

        vm.SelectedPage = vm.Backup;
        vm.Backup.Busy = new BusyState("Saving the backup", "Do not remove the drive.", "Saving…");
        Shot(window, "busy");
        vm.Backup.Busy = null;

        var dead = new DeadServer();
        vm.PhoneInbox.Server = dead;
        vm.PhoneInbox.StartServer();
        vm.SelectedPage = vm.PhoneInbox;
        Assert.Equal("Phone connection could not start", vm.PhoneInbox.Problem?.Title);
        Shot(window, "phone-server-failed");
        dead.IsListening = true;
        vm.PhoneInbox.Refresh();
        Assert.Null(vm.PhoneInbox.Problem);

        vm.Palette.Open();
        vm.Palette.Query = "xyz";
        Assert.True(vm.Palette.IsBlank);
        Shot(window, "search-no-match");
        window.Close();
    }
}
