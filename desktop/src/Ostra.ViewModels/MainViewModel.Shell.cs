using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ostra.ViewModels;

/// <summary>One step of the tour: <see cref="Target"/> names the control the window points at.</summary>
public sealed record Hint(string Target, string Title, string Text);

/// <summary>The Settings page, the light or dark choice, and the hints that show people around.</summary>
public sealed partial class MainViewModel
{
    private const string ThemeKey = "theme";
    private const string HintsKey = "hints_seen";

    private PageViewModel? _lastSettingsPage;
    private bool _hintsDue;

    public static IReadOnlyList<Hint> Hints { get; } =
    [
        new("new", "Add an entry", "Record money in, money out or a transfer. Start here every time."),
        new("entries", "Entries", "Everything you have recorded. Open one to see it, or cancel it and enter it again."),
        new("phone", "Phone inbox", "Entries sent from your phone wait here until you check and post them."),
        new("reports", "Reports", "Trial balance, ledgers, income and expenditure. Export to PDF or Excel."),
        new("bills", "Bills and reminders", "Loan instalments, card bills and anything else that falls due."),
        new("budgets", "Budgets", "Set a limit and get a warning as you get close."),
        new("theme", "Light or dark", "Switch any time. Ostra remembers your choice."),
        new("settings", "Settings", "Audit trail, PIN lock, and these hints again."),
    ];

    /// <summary>The bookkeeping screens, listed in the sidebar under the everyday pages.</summary>
    public ObservableCollection<PageViewModel> BookPages { get; private set; } = [];

    public ObservableCollection<PageViewModel> SafetySettings { get; private set; } = [];

    private IEnumerable<PageViewModel> SettingsPages => SafetySettings;

    /// <summary>The main area shows a settings screen, with the settings list beside it.</summary>
    public static string VersionText { get; } = "Version " + typeof(MainViewModel).Assembly.GetName().Version?.ToString(3);

    public bool IsSettings => SettingsPages.Contains(ContentPage);

    /// <summary>The settings list's selection. Null from the list that does not hold the page is ignored.</summary>
    public PageViewModel? SettingsSelection
    {
        get => IsSettings ? ContentPage : null;
        set
        {
            if (value is not null)
            {
                SelectedPage = value;
            }
        }
    }

    [RelayCommand]
    private void OpenSettings() => SelectedPage = _lastSettingsPage ?? SafetySettings[0];

    [ObservableProperty]
    private bool _isDark;

    [RelayCommand]
    private void SwitchTheme()
    {
        IsDark = !IsDark;
        if (!Backup.NeedsRestart)
        {
            _books.Settings.Set(ThemeKey, IsDark ? "dark" : "light");
        }
    }

    /// <summary>The step being shown, or -1 when no hints are on screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHinting), nameof(CurrentHint), nameof(HintCount), nameof(CanGoBack), nameof(NextLabel))]
    private int _hintIndex = -1;

    public bool IsHinting => HintIndex >= 0;

    public Hint? CurrentHint => IsHinting ? Hints[HintIndex] : null;

    public string HintCount => $"{HintIndex + 1} of {Hints.Count}";

    public bool CanGoBack => HintIndex > 0;

    public string NextLabel => HintIndex == Hints.Count - 1 ? "Done" : "Next";

    /// <summary>The app calls this at start-up. A first-time user gets the hints, after the PIN if there is one.</summary>
    public void StartHintsIfNew()
    {
        _hintsDue = _books.Settings.Get(HintsKey) is null;
        if (_hintsDue && !IsLocked)
        {
            ShowHints();
        }
    }

    [RelayCommand]
    private void ShowHints()
    {
        // After a restore the books are closed, so "hints seen" could not be saved.
        if (Backup.NeedsRestart)
        {
            return;
        }

        _hintsDue = false;
        Palette.Close();
        IsSidebarOpen = true;
        SelectedPage = Dashboard;
        HintIndex = 0;
    }

    [RelayCommand]
    private void NextHint()
    {
        if (HintIndex == Hints.Count - 1)
        {
            EndHints();
        }
        else if (IsHinting)
        {
            HintIndex++;
        }
    }

    [RelayCommand]
    private void PreviousHint()
    {
        if (HintIndex > 0)
        {
            HintIndex--;
        }
    }

    [RelayCommand]
    private void EndHints()
    {
        HintIndex = -1;
        _books.Settings.Set(HintsKey, "yes");
    }

    private void InitShell()
    {
        BookPages = [Accounts, Groups, Openings, YearEnd, Backup];
        SafetySettings = [Audit, PinPage];
        IsDark = _books.Settings.Get(ThemeKey) != "light";
    }
}
