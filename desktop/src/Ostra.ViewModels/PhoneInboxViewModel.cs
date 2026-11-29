using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Sync;

namespace Ostra.ViewModels;

/// <summary>One waiting phone entry, with the accounts the person picks before posting it.</summary>
public sealed partial class InboxRowViewModel : ObservableObject
{
    public InboxRowViewModel(InboxItem item, string deviceName, IReadOnlyList<AccountOption> choices, IReadOnlyList<AccountOption> money)
    {
        Item = item;
        DeviceName = deviceName;
        Choices = choices;
        MoneyAccounts = money;
        _account = choices.FirstOrDefault(a => a.Code == item.AccountCode);
        _paidFrom = money.FirstOrDefault(a => a.Code == item.PaidFromCode)
            ?? (item.Mode == PaymentMode.Cash ? money.FirstOrDefault(a => a.Name.Contains("cash", StringComparison.OrdinalIgnoreCase)) : null);
        _dateText = DateInput.ToDisplay(item.Date);
        _narration = item.Narration;
    }

    public InboxItem Item { get; }

    public string DeviceName { get; }

    public IReadOnlyList<AccountOption> Choices { get; }

    public IReadOnlyList<AccountOption> MoneyAccounts { get; }

    public bool IsIncome => Item.Kind == PhoneEntryKind.Income;

    public string KindText => IsIncome ? "Money in" : "Spend";

    public string AccountLabel => IsIncome ? "Income account" : "Spent on";

    public string MoneyLabel => IsIncome ? "Received into" : "Paid from";

    public string Amount => Item.Amount.ToDisplayString();

    public string Detail => $"{KindText} from {DeviceName}" + (Item.Mode is PaymentMode m ? ", " + m.ToString().ToUpperInvariant() : string.Empty);

    [ObservableProperty]
    private AccountOption? _account;

    [ObservableProperty]
    private AccountOption? _paidFrom;

    [ObservableProperty]
    private string _dateText;

    [ObservableProperty]
    private string _narration;

    [ObservableProperty]
    private bool _isRejecting;

    [ObservableProperty]
    private string _rejectReason = string.Empty;
}

/// <summary>A phone entry already posted or rejected, shown for a while so the person can see what happened.</summary>
public sealed record InboxHistoryRow(long Id, string Date, string Amount, string Narration, string Outcome, bool IsRejected);

/// <summary>
/// Phone inbox (SPEC §5): entries phones sent, waiting for someone to check the accounts and post them.
/// Nothing a phone sends reaches the books until it is posted here.
/// </summary>
public sealed partial class PhoneInboxViewModel : PageViewModel
{
    private readonly Books _books;

    public PhoneInboxViewModel(Books books)
        : base("Phone inbox")
    {
        _books = books;
        Refresh();
    }

    public ObservableCollection<InboxRowViewModel> Waiting { get; } = new();

    public ObservableCollection<InboxHistoryRow> Recent { get; } = new();

    public bool HasWaiting => Waiting.Count > 0;

    public bool IsEmpty => Waiting.Count == 0;

    public bool HasRecent => Recent.Count > 0;

    public string Summary => Waiting.Count switch
    {
        0 => "Nothing waiting. Entries from your phone appear here after it syncs.",
        1 => "1 entry waiting. Check the accounts, then post it.",
        int n => $"{n} entries waiting. Check the accounts, then post each one.",
    };

    /// <summary>Raised after an entry is posted or rejected, so the dashboard can update.</summary>
    public event EventHandler? Changed;

    public override void Refresh()
    {
        var accounts = _books.Accounts.ListAccounts(includeInactive: false);
        var groups = _books.Accounts.ListGroups().ToDictionary(g => g.Id);
        List<AccountOption> Of(GroupNature nature) =>
            accounts.Where(a => groups[a.GroupId].Nature == nature).Select(a => AccountOption.From(a)).ToList();
        var expense = Of(GroupNature.Expense);
        var income = Of(GroupNature.Income);
        var money = accounts.Where(a => _books.Accounts.IsCashOrBank(a) || _books.Accounts.IsCard(a)).Select(a => AccountOption.From(a, _books.Accounts.IsCashOrBank(a))).ToList();
        var incomeMoney = money.Where(a => a.IsCashOrBank).ToList();
        var names = _books.Pairing.Devices().ToDictionary(d => d.DeviceId, d => d.Name);

        Waiting.Clear();
        Recent.Clear();
        DateOnly since = _books.Clock.Today.AddDays(-30);
        foreach (InboxItem item in _books.Inbox.List())
        {
            if (item.Status == InboxStatus.Waiting)
            {
                bool isIncome = item.Kind == PhoneEntryKind.Income;
                Waiting.Add(new InboxRowViewModel(item, names.TryGetValue(item.DeviceId, out string? n) ? n : "a phone", isIncome ? income : expense, isIncome ? incomeMoney : money));
            }
            else if (item.ReceivedAt.Length >= 10 && string.CompareOrdinal(item.ReceivedAt[..10], DateInput.ToStorage(since)) >= 0)
            {
                string outcome = item.Status == InboxStatus.Posted ? "Posted as " + item.VoucherNumber : "Rejected: " + item.Reason;
                Recent.Add(new InboxHistoryRow(item.Id, DateInput.ToDisplay(item.Date), item.Amount.ToDisplayString(), item.Narration, outcome, item.Status == InboxStatus.Rejected));
            }
        }

        OnPropertyChanged(nameof(HasWaiting));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasRecent));
        OnPropertyChanged(nameof(Summary));
    }

    [RelayCommand]
    private void Post(InboxRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        if (row.Account is null)
        {
            Fail(row.IsIncome ? "Choose the income account first." : "Choose what the money was spent on first.");
            return;
        }

        if (row.PaidFrom is null)
        {
            Fail(row.IsIncome ? "Choose the cash or bank account it went into." : "Choose the cash, bank or card account it was paid from.");
            return;
        }

        if (!DateInput.TryParse(row.DateText, _books.Clock.Today, out DateOnly date))
        {
            Fail("Enter the date as dd/mm/yyyy.");
            return;
        }

        Voucher? posted = null;
        if (Try(() => posted = _books.Inbox.Post(row.Item.Id, row.Account.Id, row.PaidFrom.Id, date, row.Narration, row.Item.Mode)))
        {
            Refresh();
            Ok($"Posted as {posted!.Number}. The phone shows the number after its next sync.");
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void AskReject(InboxRowViewModel? row)
    {
        if (row is not null)
        {
            row.IsRejecting = true;
        }
    }

    [RelayCommand]
    private void CancelReject(InboxRowViewModel? row)
    {
        if (row is not null)
        {
            row.IsRejecting = false;
            row.RejectReason = string.Empty;
        }
    }

    [RelayCommand]
    private void ConfirmReject(InboxRowViewModel? row)
    {
        if (row is not null && Try(() => _books.Inbox.Reject(row.Item.Id, row.RejectReason)))
        {
            Refresh();
            Ok("Rejected. The phone shows the reason after its next sync.");
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void Restore(InboxHistoryRow? row)
    {
        if (row is not null && row.IsRejected && Try(() => _books.Inbox.Restore(row.Id)))
        {
            Refresh();
            Ok("Back in the waiting list.");
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
