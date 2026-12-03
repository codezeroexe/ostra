using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;

namespace Ostra.ViewModels;

/// <summary>The app shell: sidebar pages, the selected page, and the clock shown on every screen (§3.1).</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly Books _books;

    public MainViewModel(Books books, string? livePath = null)
    {
        _books = books;
        Dashboard = new DashboardViewModel(books);
        PinPage = new PinViewModel(books, () => HasPin = books.Pin.IsSet);
        Audit = new AuditViewModel(books);
        _hasPin = books.Pin.IsSet;
        _isLocked = _hasPin;
        Accounts = new AccountsViewModel(books);
        Groups = new GroupsViewModel(books);
        Openings = new OpeningBalancesViewModel(books, () => SelectedPage = YearEnd!);
        Entry = new VoucherEntryViewModel(books);
        PhoneInbox = new PhoneInboxViewModel(books);
        ConnectPhone = new ConnectPhoneViewModel(books);
        VoucherList = new VoucherListViewModel(books, OpenDraftInEntry);
        YearEnd = new YearEndViewModel(books);
        Import = new ImportViewModel(books, () => SelectedPage = VoucherList!);
        Reports = new ReportsViewModel(books, number =>
        {
            SelectedPage = VoucherList;
            VoucherList.GoTo(number);
        });
        Planner = new PlannerViewModel(books, (draft, onPosted) =>
        {
            OpenDraftInEntry(draft, null);
            _pendingOnPost = onPosted;
        });
        Budgets = new BudgetsViewModel(books);
        Entry.Posted += (_, _) =>
        {
            Action? pending = _pendingOnPost;
            _pendingOnPost = null;
            pending?.Invoke();
        };
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Ostra backups");
        Backup = new BackupViewModel(books, livePath ?? Books.DefaultPath, folder);
        Pages = new ObservableCollection<PageViewModel> { Dashboard, Entry, VoucherList, Reports, Planner, Budgets, Accounts, Groups, Openings, YearEnd, Audit, PinPage, Backup, Import, PhoneInbox, ConnectPhone };
        NavPages = new ObservableCollection<PageViewModel> { Dashboard, VoucherList, PhoneInbox, Reports, Planner, Budgets };
        InitShell();
        _selectedPage = Dashboard;
        _behindPage = Dashboard;
        _selectedYear = FiscalYear.For(books.Clock.Today);
        LoadBookYears();
        // Budgets has its own year picker; the sidebar follows it so the two never disagree.
        Budgets.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BudgetsViewModel.Year) && Budgets.Year is FiscalYear picked && picked != SelectedYear)
            {
                if (!BookYears.Contains(picked))
                {
                    BookYears.Insert(BookYears.Count(y => y.StartYear > picked.StartYear), picked);
                }

                SelectedYear = picked;
            }
        };
        Palette = new CommandPaletteViewModel(BuildCommands);
        Tick();
    }

    /// <summary>Pages shown in the sidebar. New voucher is a dialog opened over the current page, not a page of its own.</summary>
    public ObservableCollection<PageViewModel> NavPages { get; }

    public CommandPaletteViewModel Palette { get; }

    /// <summary>The sidebar can be hidden (Ctrl+B) to give the content the full width.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSidebarHidden))]
    private bool _isSidebarOpen = true;

    public bool IsSidebarHidden => !IsSidebarOpen;

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarOpen = !IsSidebarOpen;

    /// <summary>The page shown behind the New voucher dialog, and the one that returns when it closes.</summary>
    private PageViewModel _behindPage;

    public bool IsEntryOpen => SelectedPage == Entry;

    /// <summary>The page in the main area: the selected page, or the one behind the New voucher dialog.</summary>
    public PageViewModel ContentPage => IsEntryOpen ? _behindPage : SelectedPage;

    /// <summary>The sidebar's selection. Choosing a page there closes the New voucher dialog.</summary>
    public PageViewModel? NavSelection
    {
        get => IsSettings || BookPages.Contains(ContentPage) ? null : ContentPage == Import ? VoucherList : ContentPage == ConnectPhone ? PhoneInbox : ContentPage;
        set
        {
            if (value is not null)
            {
                SelectedPage = value;
            }
        }
    }

    /// <summary>The second sidebar list's selection. Each list ignores the null it gets when the other holds the page.</summary>
    public PageViewModel? BookSelection
    {
        get => BookPages.Contains(ContentPage) ? ContentPage : null;
        set
        {
            if (value is not null)
            {
                SelectedPage = value;
            }
        }
    }

    [RelayCommand]
    private void NewVoucher()
    {
        if (!Backup.NeedsRestart)
        {
            SelectedPage = Entry;
        }
    }

    [RelayCommand]
    private void CloseEntry()
    {
        if (IsEntryOpen)
        {
            SelectedPage = _behindPage;
        }
    }

    private IEnumerable<PaletteCommand> BuildCommands()
    {
        yield return new PaletteCommand("New entry", "Ctrl+N", NewVoucher);
        foreach (PageViewModel page in NavPages.Concat(BookPages).Concat(SettingsPages))
        {
            yield return new PaletteCommand("Go to " + page.Title, string.Empty, () => SelectedPage = page);
        }

        yield return new PaletteCommand("Show or hide the sidebar", "Ctrl+B", () => ToggleSidebar());
        yield return new PaletteCommand("Switch between light and dark", string.Empty, () => SwitchTheme());
        yield return new PaletteCommand("Show hints", string.Empty, () => ShowHints());
    }

    public ObservableCollection<PageViewModel> Pages { get; }

    public DashboardViewModel Dashboard { get; }

    public AccountsViewModel Accounts { get; }

    public GroupsViewModel Groups { get; }

    public OpeningBalancesViewModel Openings { get; }

    public ImportViewModel Import { get; }

    public YearEndViewModel YearEnd { get; }

    public ReportsViewModel Reports { get; }

    public PlannerViewModel Planner { get; }

    public BudgetsViewModel Budgets { get; }

    /// <summary>Set when the planner opens a draft: marks the bill paid once that draft is posted.</summary>
    private Action? _pendingOnPost;

    public BackupViewModel Backup { get; }

    public PinViewModel PinPage { get; }

    public AuditViewModel Audit { get; }

    /// <summary>A PIN exists, so the sidebar offers Lock.</summary>
    [ObservableProperty]
    private bool _hasPin;

    /// <summary>While true only the PIN screen is shown. Starts true when a PIN is set.</summary>
    [ObservableProperty]
    private bool _isLocked;

    [ObservableProperty]
    private string _unlockPin = string.Empty;

    [ObservableProperty]
    private bool _isPinWrong;

    [ObservableProperty]
    private string _pinMessage = string.Empty;

    private const int FreeTries = 3;
    private int _wrongTries;
    private DateTime _noTryBefore;
    private DateTime _lastUsed;

    [RelayCommand]
    private void Lock()
    {
        if (HasPin && !Backup.NeedsRestart)
        {
            Palette.Close();
            HintIndex = -1;
            PinPage.Refresh();
            UnlockPin = string.Empty;
            IsPinWrong = false;
            IsLocked = true;
        }
    }

    [RelayCommand]
    private void Unlock()
    {
        // After a few wrong PINs the next try waits: 5 seconds, doubling up to 5 minutes. Restarting Ostra resets it.
        DateTime now = _books.Clock.UtcNow;
        if (now < _noTryBefore)
        {
            UnlockPin = string.Empty;
            IsPinWrong = true;
            PinMessage = $"Try again in {(int)Math.Ceiling((_noTryBefore - now).TotalSeconds)} seconds.";
            return;
        }

        bool ok = _books.Pin.Verify(UnlockPin);
        UnlockPin = string.Empty;
        IsPinWrong = !ok;
        if (!ok)
        {
            _wrongTries++;
            PinMessage = "Wrong PIN. Try again.";
            if (_wrongTries >= FreeTries)
            {
                int wait = Math.Min(300, 5 << Math.Min(_wrongTries - FreeTries, 6));
                _noTryBefore = now.AddSeconds(wait);
                PinMessage = $"Wrong PIN. Try again in {wait} seconds.";
            }
        }
        else
        {
            _wrongTries = 0;
            _lastUsed = now;
            IsLocked = false;
            ContentPage.Refresh();
            if (_hintsDue)
            {
                ShowHints();
            }
        }
    }

    /// <summary>Called on every key press and pointer move, for the idle lock.</summary>
    public void Touch() => _lastUsed = _books.Clock.UtcNow;

    /// <summary>Locks if the idle lock is on and nothing was touched for that long.</summary>
    public void LockIfIdle()
    {
        int minutes = PinPage.IdleMinutes;
        if (!IsLocked && minutes > 0 && _books.Clock.UtcNow - _lastUsed >= TimeSpan.FromMinutes(minutes))
        {
            Lock();
        }
    }

    public VoucherEntryViewModel Entry { get; }

    public VoucherListViewModel VoucherList { get; }

    [ObservableProperty]
    private PageViewModel _selectedPage;

    [ObservableProperty]
    private string _clock = string.Empty;

    /// <summary>The years in the sidebar's drop-down, newest first.</summary>
    public ObservableCollection<FiscalYear> BookYears { get; } = new();

    /// <summary>The year picked in the sidebar. Dashboard, Entries, Reports and Budgets show it; new entries are not affected.</summary>
    [ObservableProperty]
    private FiscalYear _selectedYear;

    // Only adds, so the drop-down never loses its selection.
    private void LoadBookYears()
    {
        foreach (FiscalYear fy in _books.Years.List().Select(r => r.Year).Append(FiscalYear.For(_books.Clock.Today)))
        {
            if (!BookYears.Contains(fy))
            {
                BookYears.Insert(BookYears.Count(y => y.StartYear > fy.StartYear), fy);
            }
        }
    }

    partial void OnSelectedYearChanged(FiscalYear value)
    {
        bool current = value == FiscalYear.For(_books.Clock.Today);
        Dashboard.ViewYear = current ? null : value;
        VoucherList.ShowYear(current ? null : value);
        Reports.SetYear(value, toToday: current);
        Budgets.Year = value;
        SelectedPage.Refresh();
    }

    /// <summary>Updates the clock. The window calls this every few seconds.</summary>
    public void Tick()
    {
        DateTime local = DateTime.Now;
        Clock = DateInput.ToDisplay(DateOnly.FromDateTime(local)) + "  " + local.ToString("hh:mm tt", CultureInfo.InvariantCulture);
    }

    partial void OnSelectedPageChanged(PageViewModel value)
    {
        // After a restore the books are closed: only the Backup page, with its "close Ostra" message, may be shown.
        if (Backup.NeedsRestart && value != Backup)
        {
            SelectedPage = Backup;
            return;
        }

        if (SettingsPages.Contains(value))
        {
            _lastSettingsPage = value;
        }

        if (value != Entry)
        {
            _pendingOnPost = null;
            _behindPage = value;
        }

        OnPropertyChanged(nameof(IsEntryOpen));
        OnPropertyChanged(nameof(ContentPage));
        OnPropertyChanged(nameof(NavSelection));
        OnPropertyChanged(nameof(BookSelection));
        OnPropertyChanged(nameof(IsSettings));
        OnPropertyChanged(nameof(SettingsSelection));
        LoadBookYears();
        value.TryRefresh();
    }

    [RelayCommand]
    private void OpenImport() => SelectedPage = Import;

    [RelayCommand]
    private void OpenOpenings() => SelectedPage = Openings;

    [RelayCommand]
    private void OpenBackup() => SelectedPage = Backup;

    [RelayCommand]
    private void OpenAccounts()
    {
        SelectedPage = Accounts;
        Accounts.OpenAddCommand.Execute(null);
    }

    [RelayCommand]
    private void OpenYearEnd()
    {
        CloseEntry();
        SelectedPage = YearEnd;
    }

    [RelayCommand]
    private void GoToThisYear() => SelectedYear = FiscalYear.For(_books.Clock.Today);

    public PhoneInboxViewModel PhoneInbox { get; }

    public ConnectPhoneViewModel ConnectPhone { get; }

    [RelayCommand]
    private void OpenConnectPhone() => SelectedPage = ConnectPhone;

    [RelayCommand]
    private void OpenPhoneInbox() => SelectedPage = PhoneInbox;

    /// <summary>
    /// Gives the screens the network listener. It starts now only if a sync password exists,
    /// so someone who never uses a phone is never asked to allow network access.
    /// </summary>
    public void UsePhoneServer(IPhoneServer server)
    {
        PhoneInbox.Server = server;
        ConnectPhone.Server = server;
        if (_books.Phones.HasPassword)
        {
            PhoneInbox.StartServer();
        }

        PhoneInbox.Refresh();
    }

    private void OpenDraftInEntry(VoucherDraft draft, long? amendId)
    {
        Entry.Load(draft, amendId);
        SelectedPage = Entry;
    }
}
