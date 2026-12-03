using Ostra.Core;
using Ostra.Core.Data;
using Ostra.ViewModels;

namespace Ostra.ViewModels.Tests;

public class AuditViewModelTests
{
    [Fact]
    public void Filters_by_date_kind_and_action_and_exports_what_is_shown()
    {
        using Books books = Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));
        books.Trackers.SaveReminder(null, "Insurance", new DateOnly(2026, 11, 28), null, "Bills", string.Empty);
        books.Pin.Set(string.Empty, "1234");
        var page = new AuditViewModel(books);
        page.Refresh();

        page.Kind = "Bills and reminders";
        Assert.Equal("Reminder: Insurance", Assert.Single(page.Rows).What);
        Assert.Equal(page.Rows[0], page.Selected);

        page.Refresh();
        Assert.Equal("Bills and reminders", page.Kind);

        page.Action = "Turned on";
        Assert.Empty(page.Rows);
        Assert.False(page.ExportCommand.CanExecute("x.xlsx"));

        page.Kind = "Everything";
        string path = Path.Combine(Directory.CreateTempSubdirectory("ostra-audit-").FullName, "trail.xlsx");
        page.ExportCommand.Execute(path);
        Assert.True(File.Exists(path));
        Assert.False(page.StatusIsError);

        page.ToText = "01/11/2026";
        Assert.Empty(page.Rows);
        page.FromText = "nonsense";
        Assert.True(page.StatusIsError);
    }
}
