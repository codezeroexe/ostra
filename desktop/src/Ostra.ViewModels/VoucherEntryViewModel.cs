using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;

namespace Ostra.ViewModels;

/// <summary>
/// Manual voucher entry (§6.1). Payments and receipts use quick entry: pick the cash or bank
/// account once, then list the other accounts with an amount each. Journals and contras (or any
/// voucher with lines on both sides) use the full Dr/Cr grid. Post stays disabled while anything is
/// wrong, and <see cref="PostBlockedReason"/> says what. Posting asks for confirmation (§6.3) and
/// lists any soft warnings. The draft keeps one uuid until it posts, so a double click or retry
/// never posts twice.
/// </summary>
public sealed partial class VoucherEntryViewModel : PageViewModel
{
    private readonly Books _books;
    private Guid _uuid = Guid.NewGuid();
    private bool _rebuilding;
    private bool _shownQuick;
    private VoucherType _shownType = VoucherType.PMT;

    public VoucherEntryViewModel(Books books)
        : base("New entry")
    {
        _books = books;
        _type = Options.EntryTypes[0];
        _dateText = DateInput.ToDisplay(books.Clock.Today);
        _moneyMode = Options.PaymentModes[0];
        Lines.CollectionChanged += OnLinesChanged;
        Reset();
    }

    /// <summary>Raised after a voucher posts, so the view can put focus back on the first line (N1).</summary>
    public event EventHandler? Posted;

    public IReadOnlyList<Option<VoucherType>> Types => Options.EntryTypes;

    public IReadOnlyList<Option<PaymentMode?>> PaymentModes => Options.PaymentModes;

    public ObservableCollection<AccountOption> Accounts { get; } = new();

    public ObservableCollection<EntryLineViewModel> Lines { get; } = new();

    /// <summary>Why the voucher cannot be posted, found when Post was pressed.</summary>
    public ObservableCollection<string> Errors { get; } = new();

    /// <summary>Soft warnings shown in the confirmation. They never block posting.</summary>
    public ObservableCollection<string> Warnings { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(IsQuick), nameof(IsFull), nameof(MoneyAccountLabel), nameof(AmountHeader))]
    private Option<VoucherType> _type;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DateError))]
    private string _dateText;

    [ObservableProperty]
    private string _narration = string.Empty;

    /// <summary>Show the full Dr/Cr grid even for a payment or receipt.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQuick), nameof(IsFull))]
    private bool _useFullGrid;

    /// <summary>Quick entry: the cash, bank or card account paid from (payment) or received into (receipt).</summary>
    [ObservableProperty]
    private AccountOption? _moneyAccount;

    [ObservableProperty]
    private Option<PaymentMode?> _moneyMode;

    [ObservableProperty]
    private string _moneyRef = string.Empty;

    [ObservableProperty]
    private string _totalDebitText = "₹0.00";

    [ObservableProperty]
    private string _totalCreditText = "₹0.00";

    [ObservableProperty]
    private string _differenceText = string.Empty;

    /// <summary>Empty when the voucher can be posted. Otherwise the reason Post is disabled.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskPostCommand))]
    [NotifyPropertyChangedFor(nameof(IsBalanced), nameof(FooterHint))]
    private string _postBlockedReason = string.Empty;

    /// <summary>When set, posting replaces this voucher (void + repost) instead of adding a new one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(IsAmending))]
    private long? _amendingId;

    [ObservableProperty]
    private string _amendReason = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    private string _confirmText = string.Empty;

    public bool IsBalanced => PostBlockedReason.Length == 0;

    public bool IsConfirming => ConfirmText.Length > 0;

    /// <summary>A bad amount is already explained under its line, so the footer only points at the line.</summary>
    public string FooterHint => Lines.ToList().FindIndex(l => l.ParseError is not null) is var i && i >= 0
        ? $"Fix line {i + 1}."
        : PostBlockedReason;

    public bool IsAmending => AmendingId is not null;

    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>Payments and receipts without a reason to use the full grid.</summary>
    public bool IsQuick => !UseFullGrid && Type.Value is VoucherType.PMT or VoucherType.RCT;

    public bool IsFull => !IsQuick;

    public string MoneyAccountLabel => Type.Value == VoucherType.RCT ? "Received into" : "Paid from";

    public string AmountHeader => Type.Value == VoucherType.RCT ? "Received from" : "Paid to";

    public string ConfirmButtonText => HasWarnings ? "Post anyway" : "Yes, post";

    public string Heading => AmendingId is long id
        ? $"Edit {_books.Vouchers.Get(id).Number}"
        : $"New {Type.Label.ToLowerInvariant()} entry";

    /// <summary>The date typed, or what is wrong with it. Null when fine.</summary>
    public string? DateError => !TryReadDate(out DateOnly d)
        ? DateMistakes.For(DateText)
        : _books.Years.Find(FiscalYear.For(d)) is { IsClosed: true } closed
            ? $"Financial year {closed.Label} is closed. Choose a date in an open year."
            : null;

    private DateOnly Today => _books.Clock.Today;

    private bool TryReadDate(out DateOnly date) => DateInput.TryParse(DateText, Today, out date);

    /// <summary>Rewrites a short date ("5", "5/11") in full as dd/mm/yyyy. Called when the date box loses focus.</summary>
    public void NormalizeDate()
    {
        if (TryReadDate(out DateOnly d))
        {
            DateText = DateInput.ToDisplay(d);
        }
    }

    public override void Refresh()
    {
        Accounts.Clear();
        foreach (Core.Domain.Account a in _books.Accounts.ListAccounts(includeInactive: false))
        {
            Accounts.Add(AccountOption.From(a, _books.Accounts.IsCashOrBank(a)));
        }

        foreach (EntryLineViewModel line in Lines)
        {
            line.Account = line.Account is null ? null : Accounts.FirstOrDefault(a => a.Id == line.Account.Id);
            line.RefreshBalance();
        }

        OnPropertyChanged(nameof(DateError));
        Recalculate();
        MoneyAccount = MoneyAccount is null
            ? Accounts.FirstOrDefault(a => a.Code == "1001") ?? Accounts.FirstOrDefault(a => a.IsCashOrBank)
            : Accounts.FirstOrDefault(a => a.Id == MoneyAccount.Id);
    }

    /// <summary>Starts a blank voucher. The date, type and money account stay, as when keying in a run of entries from a passbook.</summary>
    [RelayCommand]
    public void Reset()
    {
        _uuid = Guid.NewGuid();
        AmendingId = null;
        AmendReason = string.Empty;
        ConfirmText = string.Empty;
        Narration = string.Empty;
        MoneyRef = string.Empty;
        Errors.Clear();
        Warnings.Clear();
        OnPropertyChanged(nameof(HasWarnings));
        _shownQuick = IsQuick;
        _shownType = Type.Value;
        Lines.Clear();
        FillBlankLines(IsQuick ? 3 : 2);
        Recalculate();
    }

    /// <summary>Fills the form from a draft: a duplicate (amendId null) or an edit of a posted voucher.</summary>
    public void Load(VoucherDraft draft, long? amendId)
    {
        Refresh();
        _uuid = draft.Uuid;
        AmendingId = amendId;
        AmendReason = string.Empty;
        ConfirmText = string.Empty;
        Errors.Clear();
        Warnings.Clear();
        OnPropertyChanged(nameof(HasWarnings));

        _rebuilding = true;
        try
        {
            Type = Types.FirstOrDefault(t => t.Value == draft.Type) ?? Types[0];
            DateText = DateInput.ToDisplay(draft.Date);
            Narration = draft.Narration;
            bool fits = Type.Value is VoucherType.PMT or VoucherType.RCT && TryQuickLayout(draft.Lines, Type.Value, out _, out _);
            UseFullGrid = !fits && Type.Value is VoucherType.PMT or VoucherType.RCT;
            Populate(draft.Lines, IsQuick, Type.Value);
        }
        finally
        {
            _rebuilding = false;
        }

        _shownQuick = IsQuick;
        _shownType = Type.Value;
        Recalculate();
        Ok(amendId is null
            ? "Copied. Check the date and amounts, then post."
            : "Editing. Posting cancels the original and posts this as a new number.");
    }

    partial void OnTypeChanged(Option<VoucherType> value) => Relayout();

    partial void OnUseFullGridChanged(bool value) => Relayout();

    partial void OnDateTextChanged(string value) => Recalculate();

    partial void OnMoneyAccountChanged(AccountOption? value) => Recalculate();

    partial void OnMoneyModeChanged(Option<PaymentMode?> value) => Recalculate();

    /// <summary>The layout (quick or full grid) or the payment/receipt side changed: carry the typed lines across.</summary>
    private void Relayout()
    {
        if (_rebuilding)
        {
            return;
        }

        bool wasQuick = _shownQuick;
        VoucherType wasType = _shownType;
        List<DraftLine> lines = Capture(wasQuick, wasType);
        bool toQuick = IsQuick;
        if (toQuick && !TryQuickLayout(lines, Type.Value, out _, out _) && lines.Count(l => !IsBlankDraftLine(l)) > 0)
        {
            // The typed lines don't fit one-sided entry: keep the full grid and say so.
            _rebuilding = true;
            UseFullGrid = true;
            _rebuilding = false;
            toQuick = false;
            Ok("This entry has lines on both sides, so the full Dr/Cr grid is shown.");
        }

        _rebuilding = true;
        try
        {
            Populate(lines, toQuick, Type.Value);
        }
        finally
        {
            _rebuilding = false;
        }

        _shownQuick = toQuick;
        _shownType = Type.Value;
        OnPropertyChanged(nameof(IsQuick));
        OnPropertyChanged(nameof(IsFull));
        Recalculate();
    }

    private static bool IsBlankDraftLine(DraftLine l) => l.AccountId == 0 && l.Debit.IsZero && l.Credit.IsZero;

    /// <summary>Reads the lines as typed, whatever their layout, ignoring parse errors.</summary>
    private List<DraftLine> Capture(bool quick, VoucherType type)
    {
        var list = new List<DraftLine>();
        if (quick)
        {
            Money total = Money.Zero;
            foreach (EntryLineViewModel l in Lines.Where(l => !l.IsBlank))
            {
                total += l.Amount;
                list.Add(type == VoucherType.PMT
                    ? new DraftLine(l.Account?.Id ?? 0, l.Amount, Money.Zero)
                    : new DraftLine(l.Account?.Id ?? 0, Money.Zero, l.Amount));
            }

            if (MoneyAccount is not null || !total.IsZero)
            {
                list.Add(type == VoucherType.PMT
                    ? new DraftLine(MoneyAccount?.Id ?? 0, Money.Zero, total, MoneyMode.Value, Blank(MoneyRef))
                    : new DraftLine(MoneyAccount?.Id ?? 0, total, Money.Zero, MoneyMode.Value, Blank(MoneyRef)));
            }
        }
        else
        {
            foreach (EntryLineViewModel l in Lines.Where(l => !l.IsBlank))
            {
                list.Add(new DraftLine(l.Account?.Id ?? 0, l.Debit, l.Credit, l.PaymentMode.Value, Blank(l.Reference)));
            }
        }

        return list;
    }

    /// <summary>
    /// A payment fits quick entry when exactly one line is on the money side (credit for a payment,
    /// debit for a receipt) and every other line is on the opposite side.
    /// </summary>
    private static bool TryQuickLayout(IReadOnlyList<DraftLine> lines, VoucherType type, out DraftLine? money, out List<DraftLine> others)
    {
        bool payment = type == VoucherType.PMT;
        List<DraftLine> moneySide = lines.Where(l => payment ? !l.Credit.IsZero : !l.Debit.IsZero).ToList();
        others = lines.Where(l => payment ? l.Credit.IsZero : l.Debit.IsZero).ToList();
        money = moneySide.Count == 1 ? moneySide[0] : null;
        bool otherSideOnly = others.All(l => payment ? !l.Debit.IsZero || l.AccountId != 0 : !l.Credit.IsZero || l.AccountId != 0);
        bool bothSides = lines.Any(l => !l.Debit.IsZero && !l.Credit.IsZero);
        return !bothSides && otherSideOnly && (money is not null || moneySide.Count == 0);
    }

    private void Populate(IReadOnlyList<DraftLine> lines, bool quick, VoucherType type)
    {
        Lines.Clear();
        if (quick && TryQuickLayout(lines, type, out DraftLine? money, out List<DraftLine> others))
        {
            if (money is not null)
            {
                MoneyAccount = Accounts.FirstOrDefault(a => a.Id == money.AccountId) ?? MoneyAccount;
                MoneyMode = PaymentModes.First(p => p.Value == money.PaymentMode);
                MoneyRef = money.Reference ?? string.Empty;
            }

            foreach (DraftLine l in others)
            {
                Money amount = type == VoucherType.PMT ? l.Debit : l.Credit;
                Lines.Add(NewLine(l.AccountId, amount.IsZero ? string.Empty : amount.ToIndianString(), string.Empty, string.Empty, null, null));
            }

            FillBlankLines(3);
        }
        else
        {
            foreach (DraftLine l in lines)
            {
                Lines.Add(NewLine(
                    l.AccountId,
                    string.Empty,
                    l.Debit.IsZero ? string.Empty : l.Debit.ToIndianString(),
                    l.Credit.IsZero ? string.Empty : l.Credit.ToIndianString(),
                    l.PaymentMode,
                    l.Reference));
            }

            FillBlankLines(2);
        }
    }

    private EntryLineViewModel NewLine(long accountId, string amount, string debit, string credit, PaymentMode? mode, string? reference)
    {
        var line = new EntryLineViewModel(BalanceText)
        {
            Account = accountId == 0 ? null : Accounts.FirstOrDefault(a => a.Id == accountId),
            AmountText = amount,
            DebitText = debit,
            CreditText = credit,
            PaymentMode = PaymentModes.First(p => p.Value == mode),
            Reference = reference ?? string.Empty,
        };
        return line;
    }

    private void FillBlankLines(int minimum)
    {
        if (Lines.Count > minimum)
        {
            return;
        }

        while (Lines.Count < minimum)
        {
            Lines.Add(new EntryLineViewModel(BalanceText));
        }
    }

    /// <summary>Current balance of an account in the financial year of the voucher date, as "₹1,234.00"; the full grid adds Dr or Cr, the quick form a minus sign when it is the unusual way round.</summary>
    private string BalanceText(AccountOption? account)
    {
        if (account is null)
        {
            return string.Empty;
        }

        DateOnly date = TryReadDate(out DateOnly d) ? d : Today;
        Core.Domain.FiscalYearRecord? fy = _books.Years.Find(FiscalYear.For(date));
        if (fy is null)
        {
            return "Balance ₹0.00";
        }

        Core.Domain.AccountBalance b = _books.Ledger.Balance(account.Id, fy.Id);
        if (b.Net.IsZero)
        {
            return "Balance ₹0.00";
        }

        if (IsFull)
        {
            return $"Balance {b.Closing.ToDisplayString()} {b.ClosingSide}";
        }

        return $"Balance {(b.ClosingSide == b.Account.NormalSide ? string.Empty : "−")}{b.Closing.ToDisplayString()}";
    }

    [RelayCommand]
    private void AddLine() => Lines.Add(new EntryLineViewModel(BalanceText));

    [RelayCommand]
    private void RemoveLine(EntryLineViewModel line)
    {
        if (Lines.Count > (IsQuick ? 1 : 2))
        {
            Lines.Remove(line);
        }
    }

    /// <summary>Full grid: fills the line's empty side with whatever makes the voucher balance.</summary>
    [RelayCommand]
    private void FillDifference(EntryLineViewModel line)
    {
        if (IsQuick)
        {
            return;
        }

        Money diff = Lines.Where(l => l != line).Aggregate(Money.Zero, (s, l) => s + l.Debit - l.Credit);
        if (diff.IsZero)
        {
            return;
        }

        line.DebitText = diff.IsNegative ? diff.Abs().ToIndianString() : string.Empty;
        line.CreditText = diff.IsNegative ? string.Empty : diff.ToIndianString();
    }

    /// <summary>Step 1: validate, work out warnings, and show what will be posted.</summary>
    [RelayCommand(CanExecute = nameof(IsBalanced))]
    private void AskPost()
    {
        if (!TryBuild(out VoucherDraft? draft))
        {
            return;
        }

        if (IsAmending && string.IsNullOrWhiteSpace(AmendReason))
        {
            Fail("Say why the entry is being changed. The reason is kept with the original.");
            return;
        }

        Warnings.Clear();
        foreach (string w in _books.Warnings.For(draft, Today, AmendingId))
        {
            Warnings.Add(w);
        }

        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(ConfirmButtonText));
        string verb = IsAmending ? "Replace the original with" : "Post";
        ConfirmText = $"{verb} this {Type.Label.ToLowerInvariant()} entry of {draft.TotalDebit.ToDisplayString()} dated {DateInput.ToDisplay(draft.Date)} with {draft.Lines.Count} lines?";
    }

    /// <summary>Step 2: post. Safe to press twice.</summary>
    [RelayCommand]
    private void ConfirmPost()
    {
        ConfirmText = string.Empty;
        if (!TryBuild(out VoucherDraft? draft))
        {
            return;
        }

        Voucher? posted = null;
        long? amending = AmendingId;
        bool ok = Try(() => posted = amending is long id
            ? _books.Vouchers.Amend(id, draft, AmendReason)
            : _books.Vouchers.Post(draft));
        if (!ok)
        {
            return;
        }

        string message = amending is null
            ? $"Posted {posted!.Number}."
            : $"Posted {posted!.Number}. The original is now cancelled.";
        Reset();
        foreach (EntryLineViewModel l in Lines)
        {
            l.RefreshBalance();
        }

        Ok(message);
        Posted?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void CancelPost()
    {
        ConfirmText = string.Empty;
        Warnings.Clear();
        OnPropertyChanged(nameof(HasWarnings));
    }

    private bool TryBuild([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out VoucherDraft? draft)
    {
        draft = null;
        Errors.Clear();
        if (!TryReadDate(out DateOnly date))
        {
            Errors.Add("Date: use dd/mm/yyyy, for example 25/11/2026.");
            Fail("Fix the date before posting.");
            return false;
        }

        List<DraftLine> lines = Capture(IsQuick, Type.Value);
        var candidate = new VoucherDraft(_uuid, Type.Value, date, Narration, lines);
        foreach (ValidationError e in _books.Vouchers.Validate(candidate))
        {
            Errors.Add(e.ToString());
        }

        if (Errors.Count > 0)
        {
            const string Blocked = "The entry cannot be posted yet.";
            if (Errors.Any(e => e.Contains("is closed.", StringComparison.Ordinal)))
            {
                Fail(new Problem($"{FiscalYear.For(date).Label} is closed", "The entry was not saved. Change the date, or reopen the year.", "Go to Close the year"), Blocked);
            }
            else
            {
                Fail(Blocked);
            }

            return false;
        }

        draft = candidate;
        return true;
    }

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (EntryLineViewModel l in e.OldItems?.OfType<EntryLineViewModel>() ?? Enumerable.Empty<EntryLineViewModel>())
        {
            l.PropertyChanged -= OnLineChanged;
        }

        foreach (EntryLineViewModel l in e.NewItems?.OfType<EntryLineViewModel>() ?? Enumerable.Empty<EntryLineViewModel>())
        {
            l.PropertyChanged += OnLineChanged;
        }

        if (!_rebuilding)
        {
            Recalculate();
        }
    }

    private void OnLineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EntryLineViewModel.DebitText) or nameof(EntryLineViewModel.CreditText) or nameof(EntryLineViewModel.AmountText) or nameof(EntryLineViewModel.Account))
        {
            Recalculate();
        }
    }

    private void Recalculate()
    {
        if (_rebuilding)
        {
            return;
        }

        IEnumerable<EntryLineViewModel> used = Lines.Where(l => !l.IsBlank);
        Money dr;
        Money cr;
        if (IsQuick)
        {
            dr = cr = used.Aggregate(Money.Zero, (s, l) => s + l.Amount);
        }
        else
        {
            dr = used.Aggregate(Money.Zero, (s, l) => s + l.Debit);
            cr = used.Aggregate(Money.Zero, (s, l) => s + l.Credit);
        }

        Money diff = dr - cr;
        TotalDebitText = dr.ToDisplayString();
        TotalCreditText = cr.ToDisplayString();
        DifferenceText = diff.IsZero
            ? (dr.IsZero ? string.Empty : "Balanced")
            : $"Difference {diff.Abs().ToDisplayString()} ({(diff.IsNegative ? "credits" : "debits")} higher)";
        PostBlockedReason = BlockedReason(dr, diff);
        ConfirmText = string.Empty;
    }

    /// <summary>The first thing wrong with the voucher as typed, in words. Empty if it can be posted.</summary>
    private string BlockedReason(Money total, Money diff)
    {
        if (DateError is string dateError)
        {
            return $"Date: {dateError}";
        }

        int n = 0;
        foreach (EntryLineViewModel l in Lines)
        {
            n++;
            if (l.IsBlank)
            {
                continue;
            }

            if (l.ParseError is string err)
            {
                return $"Line {n}: {err}";
            }

            bool hasAmount = IsQuick ? !l.Amount.IsZero : !l.Debit.IsZero || !l.Credit.IsZero;
            if (l.Account is null && hasAmount)
            {
                return $"Line {n}: choose an account.";
            }

            if (l.Account is not null && !hasAmount)
            {
                return $"Line {n}: enter an amount.";
            }

            if (!IsQuick && !l.Debit.IsZero && !l.Credit.IsZero)
            {
                return $"Line {n}: a line has a debit or a credit, not both.";
            }
        }

        if (total.IsZero)
        {
            return "Enter an amount.";
        }

        if (IsQuick)
        {
            return MoneyAccount is null ? $"{MoneyAccountLabel}: choose an account." : string.Empty;
        }

        return diff.IsZero ? string.Empty : $"Debits and credits differ by {diff.Abs().ToDisplayString()}.";
    }

    private static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
