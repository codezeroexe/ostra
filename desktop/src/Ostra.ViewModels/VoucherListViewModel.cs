using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

/// <summary>One account and amount in the detail panel; Extra is the method and reference.</summary>
public sealed record DetailLine(string Account, string Amount, string Extra);

public sealed record VoucherRow(
    long Id,
    string Number,
    string Date,
    string Type,
    string Particulars,
    string Narration,
    string Amount,
    string Status,
    bool IsVoid,
    bool IsSystem,
    bool InClosedYear = false,
    VoucherType Kind = VoucherType.JNL,
    string Time = "",
    string Method = "")
{
    /// <summary>A receipt is money in (+, green) and a payment is money out (−, red). Journals, contras and openings carry no sign.</summary>
    public bool IsIn => Kind == VoucherType.RCT && !IsVoid;

    public bool IsOut => Kind == VoucherType.PMT && !IsVoid;

    public string Signed => IsIn ? "+" + Amount : IsOut ? "\u2212" + Amount : Amount;
}

/// <summary>
/// Voucher register / Day Book (§6, §8.3): search by narration, number, account name or amount,
/// filter by type and dates, then duplicate, edit or void.
/// </summary>
public sealed partial class VoucherListViewModel : PageViewModel
{
    public override bool ShowsNewEntry => true;

    private readonly Books _books;
    private readonly Action<VoucherDraft, long?> _openInEntry;

    public VoucherListViewModel(Books books, Action<VoucherDraft, long?> openInEntry)
        : base("Entries")
    {
        _books = books;
        _openInEntry = openInEntry;
        _typeFilter = TypeFilters[0];
    }

    public ObservableCollection<VoucherRow> Rows { get; } = new();

    public IReadOnlyList<Option<VoucherType?>> TypeFilters { get; } = new[]
    {
        new Option<VoucherType?>(null, "All types"),
        new Option<VoucherType?>(VoucherType.PMT, "Money out"),
        new Option<VoucherType?>(VoucherType.RCT, "Money in"),
        new Option<VoucherType?>(VoucherType.JNL, "Adjustment"),
        new Option<VoucherType?>(VoucherType.CTR, "Transfer"),
        new Option<VoucherType?>(VoucherType.OPN, "Starting balance"),
    };

    [ObservableProperty]
    private string _search = string.Empty;

    [ObservableProperty]
    private Option<VoucherType?> _typeFilter;

    [ObservableProperty]
    private string _fromText = string.Empty;

    [ObservableProperty]
    private string _toText = string.Empty;

    [ObservableProperty]
    private bool _includeVoid;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(EditCommand), nameof(AskVoidCommand))]
    [NotifyPropertyChangedFor(nameof(SelectedDetail), nameof(ReplacedByNumber), nameof(ReplacesNumber), nameof(HasReplacedBy), nameof(HasReplaces), nameof(ChangeBlockedReason), nameof(HasChangeBlockedReason), nameof(HasSelected), nameof(FromLabel), nameof(ToLabel), nameof(FromLines), nameof(ToLines), nameof(DetailDate))]
    private VoucherRow? _selected;

    [ObservableProperty]
    private string _voidReason = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirmingVoid))]
    private string _confirmVoidText = string.Empty;

    public bool IsConfirmingVoid => ConfirmVoidText.Length > 0;

    /// <summary>The number of the voucher that replaced the selected one when it was edited.</summary>
    public string? ReplacedByNumber =>
        Selected is null ? null : _books.Vouchers.Get(Selected.Id) is { ReplacedById: long id } ? _books.Vouchers.Get(id).Number : null;

    /// <summary>The number of the voucher the selected one replaced.</summary>
    public string? ReplacesNumber => Selected is null ? null : _books.Vouchers.FindReplaced(Selected.Id)?.Number;

    public bool HasReplacedBy => ReplacedByNumber is not null;

    public bool HasReplaces => ReplacesNumber is not null;

    public bool HasSelected => Selected is not null;

    public string FromLabel => Selected?.Kind switch { VoucherType.PMT => "Paid from", VoucherType.RCT => "Received from", _ => "From" };

    public string ToLabel => Selected?.Kind switch { VoucherType.PMT => "Paid to", VoucherType.RCT => "Received into", _ => "To" };

    /// <summary>Where the money came from (the credit side), one line per account.</summary>
    public IReadOnlyList<DetailLine> FromLines => Side(l => l.Credit);

    /// <summary>Where the money went (the debit side).</summary>
    public IReadOnlyList<DetailLine> ToLines => Side(l => l.Debit);

    public string DetailDate => Selected is null ? string.Empty : string.Join(" · ", new[] { Selected.Date, Selected.Method }.Where(x => x.Length > 0));

    private IReadOnlyList<DetailLine> Side(Func<VoucherLine, Money> amount)
    {
        if (Selected is null)
        {
            return Array.Empty<DetailLine>();
        }

        var names = _books.Accounts.ListAccounts().ToDictionary(a => a.Id, a => a.Name);
        return _books.Vouchers.Get(Selected.Id).Lines
            .Where(l => !amount(l).IsZero)
            .Select(l => new DetailLine(names[l.AccountId], amount(l).ToDisplayString(), Describe(l)))
            .ToList();
    }

    [RelayCommand]
    private void CloseDetail() => Selected = null;

    /// <summary>The selected voucher's lines, as text (the accounting view).</summary>
    public string SelectedDetail
    {
        get
        {
            if (Selected is null)
            {
                return string.Empty;
            }

            Voucher v = _books.Vouchers.Get(Selected.Id);
            var names = _books.Accounts.ListAccounts().ToDictionary(a => a.Id, a => $"{a.Code} {a.Name}");
            IEnumerable<string> lines = v.Lines.Select(l =>
                $"{names[l.AccountId],-32} {(l.Debit.IsZero ? string.Empty : "Debit " + l.Debit.ToIndianString()),19} {(l.Credit.IsZero ? string.Empty : "Credit " + l.Credit.ToIndianString()),19}  {Describe(l)}");
            string recorded = v.CreatedUtc == default ? string.Empty : $"   (recorded {DateInput.ToDisplay(DateOnly.FromDateTime(v.CreatedLocal))} {v.CreatedLocal.ToString("hh:mm tt", System.Globalization.CultureInfo.InvariantCulture)})";
            string head = $"{v.Number}   {DateInput.ToDisplay(v.Date)}   {v.Narration}{recorded}";
            string tail = v.Status == VoucherStatus.Void ? $"\nDeleted: {v.VoidReason}" : string.Empty;
            return head + "\n" + string.Join("\n", lines) + tail;
        }
    }

    private static string Describe(VoucherLine l) =>
        string.Join("  ", new[] { l.PaymentMode is PaymentMode m ? Options.PaymentModes.First(p => p.Value == m).Label : null, l.Reference }.Where(x => !string.IsNullOrEmpty(x)));

    partial void OnSelectedChanged(VoucherRow? value) => ConfirmVoidText = string.Empty;

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnIncludeVoidChanged(bool value) => Refresh();

    partial void OnTypeFilterChanged(Option<VoucherType?> value) => Refresh();

    /// <summary>Limits the list to one year; null clears the dates and shows every entry.</summary>
    internal void ShowYear(FiscalYear? year)
    {
        FromText = year is FiscalYear f ? DateInput.ToDisplay(f.Start) : string.Empty;
        ToText = year is FiscalYear t ? DateInput.ToDisplay(t.End) : string.Empty;
    }

    partial void OnFromTextChanged(string value)
    {
        OnPropertyChanged(nameof(FromDate));
        OnPropertyChanged(nameof(HasDateFilter));
        Refresh();
    }

    partial void OnToTextChanged(string value)
    {
        OnPropertyChanged(nameof(ToDate));
        OnPropertyChanged(nameof(HasDateFilter));
        Refresh();
    }

    /// <summary>The From date for the calendar picker; null when empty or not a date. Setting it fills the text box form.</summary>
    public DateTime? FromDate
    {
        get => AsDate(FromText);
        set => FromText = FromDateTime(value);
    }

    public DateTime? ToDate
    {
        get => AsDate(ToText);
        set => ToText = FromDateTime(value);
    }

    public bool HasDateFilter => FromText.Length > 0 || ToText.Length > 0;

    private DateTime? AsDate(string text) =>
        DateInput.TryParse(text, _books.Clock.Today, out DateOnly d) ? d.ToDateTime(TimeOnly.MinValue) : null;

    private static string FromDateTime(DateTime? value) =>
        value is null ? string.Empty : DateInput.ToDisplay(DateOnly.FromDateTime(value.Value));

    [RelayCommand]
    private void ClearDates()
    {
        FromText = string.Empty;
        ToText = string.Empty;
    }

    public override void Refresh()
    {
        long? keep = Selected?.Id;
        DateOnly today = _books.Clock.Today;
        DateOnly? from = null;
        DateOnly? to = null;
        if (!string.IsNullOrWhiteSpace(FromText))
        {
            if (!DateInput.TryParse(FromText, today, out DateOnly f))
            {
                Fail("From: not a date. Use dd/mm/yyyy.");
                return;
            }

            from = f;
        }

        if (!string.IsNullOrWhiteSpace(ToText))
        {
            if (!DateInput.TryParse(ToText, today, out DateOnly t))
            {
                Fail("To: not a date. Use dd/mm/yyyy.");
                return;
            }

            to = t;
        }

        Rows.Clear();
        string text = Search.Trim();
        IReadOnlyList<Voucher> found;
        Voucher? byNumber = _books.Vouchers.FindByNumber(text);
        if (text.Length > 0 && VoucherNumber.TryParse(text, out _, out _, out _))
        {
            found = byNumber is null || (!IncludeVoid && byNumber.Status == VoucherStatus.Void) ? Array.Empty<Voucher>() : new[] { byNumber };
        }
        else
        {
            found = _books.Vouchers.List(new VoucherFilter(Type: TypeFilter.Value, From: from, To: to, Text: text.Length == 0 ? null : text, IncludeVoid: IncludeVoid));
        }

        var names = _books.Accounts.ListAccounts().ToDictionary(a => a.Id, a => a.Name);
        var closedYears = _books.Years.List().Where(y => y.IsClosed).Select(y => y.Id).ToHashSet();
        foreach (Voucher v in found.Where(v => TypeFilter.Value is null || v.Type == TypeFilter.Value).Reverse())
        {
            Rows.Add(ToRow(v, names, closedYears));
        }

        Selected = Rows.FirstOrDefault(r => r.Id == keep);
        BlankChanged();
    }

    internal static VoucherRow ToRow(Voucher v, IReadOnlyDictionary<long, string> names, ISet<long> closedYears)
    {
        return new VoucherRow(
                v.Id,
                v.Number,
                DateInput.ToDisplay(v.Date),
                Options.EntryTypes.FirstOrDefault(t => t.Value == v.Type)?.Label ?? (v.Type == VoucherType.OPN ? "Starting balance" : v.Type.ToString()),
                Particulars(v, names),
                v.Narration,
                v.TotalDebit.ToDisplayString(),
                v.Status == VoucherStatus.Void ? "Deleted" : "Posted",
                v.Status == VoucherStatus.Void,
                v.Type is VoucherType.OPN or VoucherType.CLS,
                closedYears.Contains(v.FiscalYearId),
                v.Type,
                v.CreatedUtc == default ? string.Empty : v.CreatedLocal.ToString("hh:mm tt", System.Globalization.CultureInfo.InvariantCulture),
                Methods(v));
    }

    /// <summary>The payment modes used on the voucher's lines ("Cash", "UPI, Cheque"); empty when none is recorded.</summary>
    private static string Methods(Voucher v) =>
        string.Join(", ", v.Lines.Where(l => l.PaymentMode is not null).Select(l => l.PaymentMode!.Value).Distinct()
            .Select(m => Options.PaymentModes.First(p => p.Value == m).Label));

    /// <summary>"Cash in hand → Groceries, Electricity": what the entry was, at a glance.</summary>
    private static string Particulars(Voucher v, IReadOnlyDictionary<long, string> names)
    {
        static string Side(string label, IEnumerable<string> accounts)
        {
            List<string> list = accounts.Distinct().ToList();
            if (list.Count == 0)
            {
                return string.Empty;
            }

            string shown = string.Join(", ", list.Take(2));
            return list.Count > 2 ? $"{shown} +{list.Count - 2} more" : shown;
        }

        // Money moves from the credited accounts to the debited ones: "Cash in hand → Groceries".
        string to = Side(string.Empty, v.Lines.Where(l => !l.Debit.IsZero).Select(l => names[l.AccountId]));
        string from = Side(string.Empty, v.Lines.Where(l => !l.Credit.IsZero).Select(l => names[l.AccountId]));
        return string.Join(" → ", new[] { from, to }.Where(x => x.Length > 0));
    }

    private bool HasSelection() => Selected is not null;

    private bool CanChange() => Selected is { IsVoid: false, IsSystem: false, InClosedYear: false };

    /// <summary>Why Edit and Void are unavailable for the selected voucher, shown beside them (N13).</summary>
    public string ChangeBlockedReason => Selected switch
    {
        { IsVoid: true } => "This entry is deleted.",
        { IsSystem: true } => "Opening and closing entries are made by the app. Use Close the year or Starting balances to change them.",
        { InClosedYear: true } => "Its financial year is closed. Reopen the year on the Close the year page to change it.",
        _ => string.Empty,
    };

    public bool HasChangeBlockedReason => ChangeBlockedReason.Length > 0;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Duplicate()
    {
        if (Selected is not null)
        {
            _openInEntry(_books.Vouchers.Duplicate(Selected.Id, _books.Clock.Today), null);
        }
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private void Edit()
    {
        if (Selected is not null)
        {
            _openInEntry(_books.Vouchers.ToDraft(Selected.Id), Selected.Id);
        }
    }

    [RelayCommand]
    private void ShowReplacedBy() => GoTo(ReplacedByNumber);

    [RelayCommand]
    private void ShowReplaces() => GoTo(ReplacesNumber);

    /// <summary>Shows one voucher by its number, void or not, with the filters cleared.</summary>
    public void GoTo(string? number)
    {
        if (number is null)
        {
            return;
        }

        IncludeVoid = true;
        TypeFilter = TypeFilters[0];
        FromText = string.Empty;
        ToText = string.Empty;
        Search = number;
        Selected = Rows.FirstOrDefault(r => r.Number == number);
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private void AskVoid()
    {
        if (Selected is null)
        {
            return;
        }

        VoidReason = string.Empty;
        Ok(string.Empty);
        ConfirmVoidText = $"{Selected.Number} ({Selected.Amount}) is taken out of the list, balances and reports. Turn on Show deleted to see it again.";
    }

    [RelayCommand]
    private void ConfirmVoid()
    {
        if (Selected is null)
        {
            ConfirmVoidText = string.Empty;
            return;
        }

        // A reason is optional; the audit trail records "Deleted" when none is given.
        string reason = string.IsNullOrWhiteSpace(VoidReason) ? "Deleted" : VoidReason.Trim();
        string number = Selected.Number;
        long id = Selected.Id;
        if (Try(() => _books.Vouchers.Void(id, reason)))
        {
            ConfirmVoidText = string.Empty;
            VoidReason = string.Empty;
            Refresh();
            Ok($"{number} is deleted. Its number will not be reused.");
        }
    }

    [RelayCommand]
    private void CancelVoid() => ConfirmVoidText = string.Empty;
}
