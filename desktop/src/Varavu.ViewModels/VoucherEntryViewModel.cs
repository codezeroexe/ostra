using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Varavu.Core;
using Varavu.Core.Domain;

namespace Varavu.ViewModels;

/// <summary>
/// Manual voucher entry (§6.1). Totals and the difference update as you type; Post stays
/// disabled until debits equal credits. Posting asks for confirmation first (§6.3).
/// The draft keeps one uuid until it posts, so a double click or retry never posts twice.
/// </summary>
public sealed partial class VoucherEntryViewModel : PageViewModel
{
    private readonly Books _books;
    private Guid _uuid = Guid.NewGuid();

    public VoucherEntryViewModel(Books books)
        : base("New voucher")
    {
        _books = books;
        _type = Options.EntryTypes[0];
        _dateText = DateInput.ToDisplay(books.Clock.Today);
        Lines.CollectionChanged += OnLinesChanged;
        Reset();
    }

    public IReadOnlyList<Option<VoucherType>> Types => Options.EntryTypes;

    public IReadOnlyList<Option<PaymentMode?>> PaymentModes => Options.PaymentModes;

    public ObservableCollection<AccountOption> Accounts { get; } = new();

    public ObservableCollection<EntryLineViewModel> Lines { get; } = new();

    public ObservableCollection<string> Errors { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading))]
    private Option<VoucherType> _type;

    [ObservableProperty]
    private string _dateText;

    [ObservableProperty]
    private string _narration = string.Empty;

    [ObservableProperty]
    private string _totalDebitText = "₹0.00";

    [ObservableProperty]
    private string _totalCreditText = "₹0.00";

    [ObservableProperty]
    private string _differenceText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskPostCommand))]
    private bool _isBalanced;

    /// <summary>When set, posting replaces this voucher (void + repost) instead of adding a new one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(IsAmending))]
    private long? _amendingId;

    [ObservableProperty]
    private string _amendReason = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    private string _confirmText = string.Empty;

    public bool IsConfirming => ConfirmText.Length > 0;

    public bool IsAmending => AmendingId is not null;

    public string Heading => AmendingId is long id
        ? $"Edit {_books.Vouchers.Get(id).Number}"
        : $"New {Type.Label.ToLowerInvariant()} voucher";

    public override void Refresh()
    {
        Accounts.Clear();
        foreach (var a in _books.Accounts.ListAccounts(includeInactive: false))
        {
            Accounts.Add(AccountOption.From(a));
        }

        foreach (EntryLineViewModel line in Lines)
        {
            line.Account = line.Account is null ? null : Accounts.FirstOrDefault(a => a.Id == line.Account.Id);
        }
    }

    /// <summary>Starts a blank voucher with two empty lines.</summary>
    [RelayCommand]
    public void Reset()
    {
        _uuid = Guid.NewGuid();
        AmendingId = null;
        AmendReason = string.Empty;
        ConfirmText = string.Empty;
        Narration = string.Empty;
        DateText = DateInput.ToDisplay(_books.Clock.Today);
        Errors.Clear();
        Lines.Clear();
        Lines.Add(new EntryLineViewModel());
        Lines.Add(new EntryLineViewModel());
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
        Type = Types.FirstOrDefault(t => t.Value == draft.Type) ?? Types[0];
        DateText = DateInput.ToDisplay(draft.Date);
        Narration = draft.Narration;
        Errors.Clear();
        Lines.Clear();
        foreach (DraftLine l in draft.Lines)
        {
            Lines.Add(new EntryLineViewModel
            {
                Account = Accounts.FirstOrDefault(a => a.Id == l.AccountId),
                DebitText = l.Debit.IsZero ? string.Empty : l.Debit.ToIndianString(),
                CreditText = l.Credit.IsZero ? string.Empty : l.Credit.ToIndianString(),
                PaymentMode = PaymentModes.First(p => p.Value == l.PaymentMode),
                Reference = l.Reference ?? string.Empty,
            });
        }

        Recalculate();
        Ok(amendId is null ? "Copied. Check the date and amounts, then post." : "Editing. Posting voids the original and posts this as a new number.");
    }

    [RelayCommand]
    private void AddLine() => Lines.Add(new EntryLineViewModel());

    [RelayCommand]
    private void RemoveLine(EntryLineViewModel line)
    {
        if (Lines.Count > 2)
        {
            Lines.Remove(line);
        }
    }

    /// <summary>Fills the selected line's empty side with whatever makes the voucher balance.</summary>
    [RelayCommand]
    private void Balance(EntryLineViewModel line)
    {
        Recalculate();
        Money diff = Lines.Where(l => l != line).Aggregate(Money.Zero, (s, l) => s + l.Debit - l.Credit);
        if (diff.IsZero)
        {
            return;
        }

        line.DebitText = diff.IsNegative ? diff.Abs().ToIndianString() : string.Empty;
        line.CreditText = diff.IsNegative ? string.Empty : diff.ToIndianString();
    }

    /// <summary>Step 1: validate and show what will be posted.</summary>
    [RelayCommand(CanExecute = nameof(IsBalanced))]
    private void AskPost()
    {
        if (!TryBuild(out VoucherDraft? draft))
        {
            return;
        }

        if (IsAmending && string.IsNullOrWhiteSpace(AmendReason))
        {
            Fail("Say why the voucher is being changed. The reason is kept with the original.");
            return;
        }

        string verb = IsAmending ? "Replace the original with" : "Post";
        ConfirmText = $"{verb} a {Type.Label.ToLowerInvariant()} of {draft.TotalDebit.ToDisplayString()} dated {DateInput.ToDisplay(draft.Date)} with {draft.Lines.Count} lines?";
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
            : $"Posted {posted!.Number}. The original is now void.";
        Reset();
        Ok(message);
    }

    [RelayCommand]
    private void CancelPost() => ConfirmText = string.Empty;

    private bool TryBuild([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out VoucherDraft? draft)
    {
        draft = null;
        Errors.Clear();
        if (!DateInput.TryParse(DateText, out DateOnly date))
        {
            Errors.Add("Date: use dd/mm/yyyy, for example 25/11/2026.");
        }

        var lines = new List<DraftLine>();
        for (int i = 0; i < Lines.Count; i++)
        {
            EntryLineViewModel l = Lines[i];
            if (l.IsBlank)
            {
                continue;
            }

            if (l.ParseError is string err)
            {
                Errors.Add($"Line {i + 1}: {err}");
                continue;
            }

            lines.Add(new DraftLine(l.Account?.Id ?? 0, l.Debit, l.Credit, l.PaymentMode.Value, Blank(l.Reference), null));
        }

        if (Errors.Count > 0)
        {
            Fail("Fix the highlighted problems before posting.");
            return false;
        }

        var candidate = new VoucherDraft(_uuid, Type.Value, date, Narration, lines);
        foreach (ValidationError e in _books.Vouchers.Validate(candidate))
        {
            Errors.Add(e.ToString());
        }

        if (Errors.Count > 0)
        {
            Fail("The voucher cannot be posted yet.");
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

        Recalculate();
    }

    private void OnLineChanged(object? sender, PropertyChangedEventArgs e) => Recalculate();

    private void Recalculate()
    {
        Money dr = Lines.Aggregate(Money.Zero, (s, l) => s + l.Debit);
        Money cr = Lines.Aggregate(Money.Zero, (s, l) => s + l.Credit);
        Money diff = dr - cr;
        TotalDebitText = dr.ToDisplayString();
        TotalCreditText = cr.ToDisplayString();
        DifferenceText = diff.IsZero
            ? (dr.IsZero ? string.Empty : "Balanced")
            : $"Difference {diff.Abs().ToDisplayString()} ({(diff.IsNegative ? "credits" : "debits")} higher)";
        IsBalanced = diff.IsZero && !dr.IsZero && Lines.All(l => l.ParseError is null || l.IsBlank);
        ConfirmText = string.Empty;
    }

    private static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>One row of the voucher grid. Amounts are text so the person can type freely.</summary>
public sealed partial class EntryLineViewModel : ObservableObject
{
    [ObservableProperty]
    private AccountOption? _account;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Debit), nameof(ParseError))]
    private string _debitText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Credit), nameof(ParseError))]
    private string _creditText = string.Empty;

    [ObservableProperty]
    private Option<PaymentMode?> _paymentMode = Options.PaymentModes[0];

    [ObservableProperty]
    private string _reference = string.Empty;

    public Money Debit => Money.TryParse(DebitText, out Money m) ? m : Money.Zero;

    public Money Credit => Money.TryParse(CreditText, out Money m) ? m : Money.Zero;

    public bool IsBlank => Account is null && string.IsNullOrWhiteSpace(DebitText) && string.IsNullOrWhiteSpace(CreditText);

    /// <summary>A problem with what was typed in this row, or null.</summary>
    public string? ParseError
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(DebitText) && !Money.TryParse(DebitText, out _))
            {
                return $"\"{DebitText}\" is not an amount.";
            }

            if (!string.IsNullOrWhiteSpace(CreditText) && !Money.TryParse(CreditText, out _))
            {
                return $"\"{CreditText}\" is not an amount.";
            }

            return null;
        }
    }
}
