using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

public sealed record InboxRow(InboxItem Item, string Title, string Detail, string Amount, bool IsProblem);

/// <summary>Entries the phone sent, to be checked and posted one at a time.</summary>
public sealed partial class PhoneInboxViewModel : PageViewModel
{
    public const string MoneyOut = "Money out";
    public const string MoneyIn = "Money in";
    public const string Moved = "Moved";

    private readonly Books _books;
    private long? _shown;

    public PhoneInboxViewModel(Books books)
        : base("Phone inbox")
    {
        _books = books;
        books.Inbox.Changed += (_, _) => Load();
        Load();
    }

    /// <summary>Set by the shell so the subtitle can say whether the computer is receiving.</summary>
    public IPhoneServer? Server { get; set; }

    public ObservableCollection<InboxRow> Rows { get; } = new();

    public ObservableCollection<AccountOption> Accounts { get; } = new();

    public IReadOnlyList<string> Types { get; } = [MoneyOut, MoneyIn, Moved];

    public ObservableCollection<string> Warnings { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    private InboxRow? _selected;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private bool _hasRows;

    [ObservableProperty]
    private string _dateText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountLabel), nameof(OtherLabel))]
    private string _type = MoneyOut;

    [ObservableProperty]
    private AccountOption? _account;

    [ObservableProperty]
    private AccountOption? _other;

    [ObservableProperty]
    private string _amountText = string.Empty;

    [ObservableProperty]
    private string _narration = string.Empty;

    [ObservableProperty]
    private bool _isRejecting;

    [ObservableProperty]
    private string _rejectReason = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PostText))]
    private bool _hasWarnings;

    public bool HasSelected => Selected is not null;

    public string AccountLabel => Type == MoneyIn ? "Received from" : Type == Moved ? "Moved to" : "Paid to";

    public string OtherLabel => Type == MoneyIn ? "Received into" : Type == Moved ? "Moved from" : "Paid from";

    public string PostText => HasWarnings ? "Post anyway" : "Post";

    private Problem? _serverProblem;

    /// <summary>Starts receiving from the phone. A failure stays on the page until a try works.</summary>
    public void StartServer()
    {
        try
        {
            Server?.Start();
            _serverProblem = null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _serverProblem = new Problem("Phone connection could not start",
                "Check that Windows Firewall allows Ostra and that this computer is on Wi-Fi.", "Try again", StartServer);
        }

        Problem = _serverProblem;
    }

    public override void Refresh()
    {
        Status = string.Empty;
        StatusIsError = false;
        if (Server?.IsListening == true)
        {
            _serverProblem = null; // started since, e.g. from Connect a phone
        }

        Problem = _serverProblem;
        _shown = null;
        Load();
    }

    partial void OnSelectedChanged(InboxRow? value)
    {
        // A new entry arriving rebuilds the list; what is being typed for the same entry stays.
        if (value is null || value.Item.Id == _shown)
        {
            return;
        }

        InboxItem item = value.Item;
        _shown = item.Id;
        DateText = DateInput.ToDisplay(item.Date ?? _books.Clock.Today);
        Type = item.Kind switch { PhoneEntryKind.Income => MoneyIn, PhoneEntryKind.Transfer => Moved, _ => MoneyOut };
        Account = Accounts.FirstOrDefault(a => a.Code == item.AccountCode);
        Other = Accounts.FirstOrDefault(a => a.Code == item.PaidFromCode);
        AmountText = item.Amount.IsZero ? string.Empty : item.Amount.ToIndianString();
        Narration = item.Narration;
        IsRejecting = false;
        RejectReason = string.Empty;
        ClearWarnings();
    }

    partial void OnDateTextChanged(string value) => ClearWarnings();

    partial void OnTypeChanged(string value) => ClearWarnings();

    partial void OnAccountChanged(AccountOption? value) => ClearWarnings();

    partial void OnOtherChanged(AccountOption? value) => ClearWarnings();

    partial void OnAmountTextChanged(string value) => ClearWarnings();

    [RelayCommand]
    private void Post()
    {
        if (Selected is not { Item: var item })
        {
            return;
        }

        if (!DateInput.TryParse(DateText, _books.Clock.Today, out DateOnly date))
        {
            Fail("Type the date as dd/MM/yyyy.");
            return;
        }

        if (Account is null || Other is null)
        {
            Fail($"Choose both accounts: {AccountLabel} and {OtherLabel}.");
            return;
        }

        if (Account.Id == Other.Id)
        {
            Fail($"{AccountLabel} and {OtherLabel} are the same account.");
            return;
        }

        if (!Money.TryParse(AmountText, out Money amount) || amount.IsZero || amount.IsNegative)
        {
            Fail("Type the amount.");
            return;
        }

        PhoneEntryKind kind = Type == MoneyIn ? PhoneEntryKind.Income : Type == Moved ? PhoneEntryKind.Transfer : PhoneEntryKind.Expense;
        bool warned = HasWarnings;
        Try(() =>
        {
            VoucherDraft draft = _books.Inbox.Draft(item.Uuid, kind, date, Account.Id, Other.Id, amount, item.Mode, item.Reference, Narration);
            if (!warned)
            {
                var errors = _books.Vouchers.Validate(draft);
                if (errors.Count > 0)
                {
                    Fail(errors[0].Message);
                    return;
                }

                foreach (string w in _books.Warnings.For(draft, _books.Clock.Today))
                {
                    Warnings.Add(w);
                }

                if (Warnings.Count > 0)
                {
                    HasWarnings = true;
                    Status = string.Empty;
                    StatusIsError = false;
                    return;
                }
            }

            Voucher posted = _books.Inbox.Post(item.Id, draft);
            Ok($"Posted {posted.Number}.");
        });
    }

    [RelayCommand]
    private void AskReject()
    {
        ClearWarnings();
        IsRejecting = true;
    }

    [RelayCommand]
    private void CancelReject() => IsRejecting = false;

    [RelayCommand]
    private void Reject()
    {
        if (Selected is { Item: var item } && Try(() => _books.Inbox.Reject(item.Id, RejectReason)))
        {
            Ok("Rejected. The phone is told why at its next sync.");
        }
    }

    private void ClearWarnings()
    {
        Warnings.Clear();
        HasWarnings = false;
    }

    private void Load() => Try(() =>
    {
        var accounts = _books.Accounts.ListAccounts();
        var options = accounts.Where(a => a.IsActive).Select(a => AccountOption.From(a, _books.Accounts.IsCashOrBank(a))).ToList();
        if (!options.SequenceEqual(Accounts))
        {
            long? account = Account?.Id, other = Other?.Id;
            Accounts.Clear();
            options.ForEach(Accounts.Add);
            Account = Accounts.FirstOrDefault(a => a.Id == account);
            Other = Accounts.FirstOrDefault(a => a.Id == other);
        }

        long? keep = Selected?.Item.Id;
        Rows.Clear();
        foreach (InboxItem item in _books.Inbox.Pending())
        {
            Rows.Add(Row(item, accounts));
        }

        HasRows = Rows.Count > 0;
        BlankChanged();
        Badge = HasRows ? Rows.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
        Selected = Rows.FirstOrDefault(r => r.Item.Id == keep) ?? Rows.FirstOrDefault();
        Subtitle = Describe();
    });

    private InboxRow Row(InboxItem item, IReadOnlyList<Account> accounts)
    {
        string? name = accounts.FirstOrDefault(a => a.Code == item.AccountCode)?.Name;
        string date = item.Date is DateOnly d ? DateInput.ToDisplay(d) : "No date";
        string? problem = _books.Inbox.Problem(item);
        string kind = item.Kind switch { PhoneEntryKind.Income => "money in", PhoneEntryKind.Transfer => "moved", PhoneEntryKind.Note => "note", _ => "money out" };
        string title = item.Narration.Length > 0 ? item.Narration : name ?? "Entry from your phone";
        string detail = problem is null
            ? $"{date}, {kind}, {name}, from your phone"
            : $"{date}, {char.ToLowerInvariant(problem[0])}{problem[1..]}";
        return new InboxRow(item, title, detail, item.Amount.IsZero ? string.Empty : item.Amount.ToDisplayString(), problem is not null);
    }

    private string Describe()
    {
        if (!_books.Phones.HasPassword)
        {
            return "Connect a phone to start receiving entries.";
        }

        string state = Server is { IsListening: false } ? "Not receiving. Open Connect a phone to see why." : "Ready to receive on home Wi-Fi.";
        return _books.Phones.Devices().FirstOrDefault()?.LastSeenUtc is DateTime seen ? $"{state} Last sync {When(seen, _books.Clock)}." : state;
    }

    internal static string When(DateTime utc, Core.Data.IClock clock)
    {
        DateTime local = utc.AddMinutes(330);
        string day = DateOnly.FromDateTime(local) == clock.Today ? "today" : DateInput.ToDisplay(DateOnly.FromDateTime(local));
        return day + ", " + local.ToString("hh:mm tt", CultureInfo.InvariantCulture);
    }
}
