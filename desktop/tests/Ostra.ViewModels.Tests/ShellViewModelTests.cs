using Ostra.Core;
using Xunit;

namespace Ostra.ViewModels.Tests;

public class ShellViewModelTests
{
    [Fact]
    public void Setup_screens_live_in_settings_not_the_sidebar()
    {
        using Books books = Helpers.NewBooks();
        var main = new MainViewModel(books);
        Assert.Equal(6, main.NavPages.Count);
        Assert.DoesNotContain(main.Backup, main.NavPages);

        main.OpenSettingsCommand.Execute(null);
        Assert.True(main.IsSettings);
        Assert.Same(main.Audit, main.SettingsSelection);
        Assert.Null(main.NavSelection);

        main.SettingsSelection = main.PinPage;
        main.SettingsSelection = null;
        main.SelectedPage = main.Dashboard;
        Assert.False(main.IsSettings);
        main.OpenSettingsCommand.Execute(null);
        Assert.Same(main.PinPage, main.ContentPage);
    }

    [Fact]
    public void Dark_comes_first_and_the_choice_is_remembered()
    {
        using Books books = Helpers.NewBooks();
        var main = new MainViewModel(books);
        Assert.True(main.IsDark);

        main.SwitchThemeCommand.Execute(null);

        Assert.False(new MainViewModel(books).IsDark);
    }

    [Fact]
    public void Hints_show_once_and_can_be_asked_for_again()
    {
        using Books books = Helpers.NewBooks();
        var main = new MainViewModel(books);
        main.StartHintsIfNew();
        Assert.Equal("1 of 8", main.HintCount);

        for (int i = 1; i < MainViewModel.Hints.Count; i++)
        {
            main.NextHintCommand.Execute(null);
        }

        Assert.Equal("Done", main.NextLabel);
        main.NextHintCommand.Execute(null);
        Assert.False(main.IsHinting);

        var again = new MainViewModel(books);
        again.StartHintsIfNew();
        Assert.False(again.IsHinting);
        again.ShowHintsCommand.Execute(null);
        Assert.True(again.IsHinting);
    }

    [Fact]
    public void With_a_PIN_the_hints_wait_until_the_app_is_unlocked()
    {
        using Books books = Helpers.NewBooks();
        books.Pin.Set(string.Empty, "4821");
        var main = new MainViewModel(books);
        main.StartHintsIfNew();
        Assert.False(main.IsHinting);

        main.UnlockPin = "4821";
        main.UnlockCommand.Execute(null);

        Assert.True(main.IsHinting);
    }

    [Fact]
    public void No_hints_after_a_restore_because_the_books_are_closed()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ostra-hints-" + Guid.NewGuid().ToString("N"));
        try
        {
            string live = Path.Combine(dir, "live.db");
            using Books books = Books.Open(live);
            var main = new MainViewModel(books, live);
            main.Backup.BackupPath = Path.Combine(dir, "saved.db");
            main.Backup.BackUpCommand.Execute(null);
            main.Backup.RestorePath = main.Backup.BackupPath;
            main.Backup.AskRestoreCommand.Execute(null);
            main.Backup.ConfirmActionCommand.Execute(null);
            Assert.True(main.Backup.NeedsRestart);

            main.ShowHintsCommand.Execute(null);

            Assert.False(main.IsHinting);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
