using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

/// <summary>One line of the selected voucher, for the detail card under the list.</summary>
public sealed record DetailLine(string Code, string Account, string Debit, string Credit, string Note);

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
    [NotifyPropertyChangedFor(nameof(SelectedDetail), nameof(SelectedLines), nameof(SelectedTitle), nameof(SelectedMeta), nameof(SelectedVoidNote), nameof(IsDetailShown), nameof(ReplacedByNumber), nameof(ReplacesNumber), nameof(HasReplacedBy), nameof(HasReplaces), nameof(ChangeBlockedReason), nameof(HasChangeBlockedReason))]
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

    /// <summary>The selected voucher's lines, as text.</summary>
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
                $"{names[l.AccountId],-32} {(l.Debit.IsZero ? string.Empty : "Dr " + l.Debit.ToIndianString()),16} {(l.Credit.IsZero ? string.Empty : "Cr " + l.Credit.ToIndianString()),16}  {Describe(l)}");
            string recorded = v.CreatedUtc == default ? string.Empty : $"   (recorded {DateInput.ToDisplay(DateOnly.FromDateTime(v.CreatedLocal))} {v.CreatedLocal.ToString("hh:mm tt", System.Globalization.CultureInfo.InvariantCulture)})";
            string head = $"{v.Number}   {DateInput.ToDisplay(v.Date)}   {v.Narration}{recorded}";
            string tail = v.Status == VoucherStatus.Void ? $"\nVOID: {v.VoidReason}" : string.Empty;
            return head + "\n" + string.Join("\n", lines) + tail;
        }
    }

    /// <summary>True while an entry is selected, so the detail card shows.</summary>
    public bool IsDetailShown => Selected is not null;

    /// <summary>The selected voucher's lines as rows: account, debit, credit, and method or reference.</summary>
    public IReadOnlyList<DetailLine> SelectedLines
    {
        get
        {
            if (Selected is null)
            {
                return Array.Empty<DetailLine>();
            }

            Voucher v = _books.Vouchers.Get(Selected.Id);
            var accounts = _books.Accounts.ListAccounts().ToDictionary(a => a.Id);
            return v.Lines.Select(l => new DetailLine(
                accounts[l.AccountId].Code,
                accounts[l.AccountId].Name,
                l.Debit.IsZero ? string.Empty : l.Debit.ToIndianString(),
                l.Credit.IsZero ? string.Empty : l.Credit.ToIndianString(),
                Describe(l))).ToList();
        }
    }

    /// <summary>The selected voucher's narration, or its number when it has none.</summary>
    public string SelectedTitle
    {
        get
        {
            if (Selected is null)
            {
                return string.Empty;
            }

            Voucher v = _books.Vouchers.Get(Selected.Id);
            return string.IsNullOrWhiteSpace(v.Narration) ? v.Number : v.Narration;
        }
    }

    /// <summary>Number, date and when it was recorded, on one quiet line.</summary>
    public string SelectedMeta
    {
        get
        {
            if (Selected is null)
            {
                return string.Empty;
            }

            Voucher v = _books.Vouchers.Get(Selected.Id);
            string meta = $"{v.Number}  ·  {DateInput.ToDisplay(v.Date)}";
            if (v.CreatedUtc != default)
            {
                meta += $"  ·  recorded {DateInput.ToDisplay(DateOnly.FromDateTime(v.CreatedLocal))} {v.CreatedLocal.ToString("hh:mm tt", System.Globalization.CultureInfo.InvariantCulture)}";
            }

            return meta;
        }
    }

    /// <summary>"Void: reason" for a voided voucher, otherwise empty.</summary>
    public string SelectedVoidNote =>
        Selected is not null && _books.Vouchers.Get(Selected.Id) is { Status: VoucherStatus.Void } v ? $"Void: {v.VoidReason}" : string.Empty;

    private static string Describe(VoucherLine l) =>
        string.Join("  ", new[] { l.PaymentMode is PaymentMode m ? Options.PaymentModes.First(p => p.Value == m).Label : null, l.Reference }.Where(x => !string.IsNullOrEmpty(x)));

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnIncludeVoidChanged(bool value) => Refresh();

    partial void OnTypeFilterChanged(Option<VoucherType?> value) => Refresh();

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
                v.Status == VoucherStatus.Void ? "Void" : "Posted",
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

    /// <summary>"Dr Groceries, Electricity · Cr Cash in hand": what the entry was, at a glance.</summary>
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
        { IsVoid: true } => "This entry is void.",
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

        if (string.IsNullOrWhiteSpace(VoidReason))
        {
            Fail("Enter a reason for voiding this entry.");
            return;
        }

        ConfirmVoidText = $"Void {Selected.Number} ({Selected.Amount})? It stays in the register marked void, and balances update.";
    }

    [RelayCommand]
    private void ConfirmVoid()
    {
        ConfirmVoidText = string.Empty;
        if (Selected is null)
        {
            return;
        }

        string number = Selected.Number;
        long id = Selected.Id;
        if (Try(() => _books.Vouchers.Void(id, VoidReason)))
        {
            VoidReason = string.Empty;
            Refresh();
            Ok($"{number} is void. Its number will not be reused.");
        }
    }

    [RelayCommand]
    private void CancelVoid() => ConfirmVoidText = string.Empty;
}
