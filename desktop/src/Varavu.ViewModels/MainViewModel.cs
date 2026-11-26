using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Varavu.Core;
using Varavu.Core.Domain;

namespace Varavu.ViewModels;

/// <summary>The app shell: sidebar pages, the selected page, and the clock shown on every screen (§3.1).</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly Books _books;

    public MainViewModel(Books books)
    {
        _books = books;
        Dashboard = new DashboardViewModel(books);
        Accounts = new AccountsViewModel(books);
        Groups = new GroupsViewModel(books);
        Openings = new OpeningBalancesViewModel(books);
        Entry = new VoucherEntryViewModel(books);
        VoucherList = new VoucherListViewModel(books, OpenDraftInEntry);
        Pages = new ObservableCollection<PageViewModel> { Dashboard, Entry, VoucherList, Accounts, Groups, Openings };
        _selectedPage = Dashboard;
        Tick();
    }

    public ObservableCollection<PageViewModel> Pages { get; }

    public DashboardViewModel Dashboard { get; }

    public AccountsViewModel Accounts { get; }

    public GroupsViewModel Groups { get; }

    public OpeningBalancesViewModel Openings { get; }

    public VoucherEntryViewModel Entry { get; }

    public VoucherListViewModel VoucherList { get; }

    [ObservableProperty]
    private PageViewModel _selectedPage;

    [ObservableProperty]
    private string _clock = string.Empty;

    [ObservableProperty]
    private string _fiscalYearLabel = string.Empty;

    /// <summary>Updates the clock. The window calls this every few seconds.</summary>
    public void Tick()
    {
        DateTime local = DateTime.Now;
        Clock = DateInput.ToDisplay(DateOnly.FromDateTime(local)) + "  " + local.ToString("hh:mm tt", CultureInfo.InvariantCulture);
        FiscalYearLabel = "Financial year (FY) " + FiscalYear.For(_books.Clock.Today).Label;
    }

    partial void OnSelectedPageChanged(PageViewModel value) => value.Refresh();

    private void OpenDraftInEntry(VoucherDraft draft, long? amendId)
    {
        Entry.Load(draft, amendId);
        SelectedPage = Entry;
    }
}
