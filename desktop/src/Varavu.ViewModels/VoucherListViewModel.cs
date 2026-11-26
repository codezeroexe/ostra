using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Varavu.Core;
using Varavu.Core.Domain;
using Varavu.Core.Services;

namespace Varavu.ViewModels;

public sealed record VoucherRow(long Id, string Number, string Date, string Narration, string Amount, string Status, bool IsVoid, bool IsSystem);

/// <summary>Voucher search (§6): find by number or text, then duplicate, edit or void.</summary>
public sealed partial class VoucherListViewModel : PageViewModel
{
    private readonly Books _books;
    private readonly Action<VoucherDraft, long?> _openInEntry;

    public VoucherListViewModel(Books books, Action<VoucherDraft, long?> openInEntry)
        : base("Vouchers")
    {
        _books = books;
        _openInEntry = openInEntry;
    }

    public ObservableCollection<VoucherRow> Rows { get; } = new();

    [ObservableProperty]
    private string _search = string.Empty;

    [ObservableProperty]
    private bool _includeVoid;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(EditCommand), nameof(AskVoidCommand))]
    [NotifyPropertyChangedFor(nameof(SelectedDetail))]
    private VoucherRow? _selected;

    [ObservableProperty]
    private string _voidReason = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirmingVoid))]
    private string _confirmVoidText = string.Empty;

    public bool IsConfirmingVoid => ConfirmVoidText.Length > 0;

    /// <summary>The selected voucher's lines, as text, for the placeholder detail panel.</summary>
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
                $"{names[l.AccountId],-32} {(l.Debit.IsZero ? string.Empty : "Dr " + l.Debit.ToIndianString()),16} {(l.Credit.IsZero ? string.Empty : "Cr " + l.Credit.ToIndianString()),16}  {l.PaymentMode?.ToDb()}");
            string head = $"{v.Number}   {DateInput.ToDisplay(v.Date)}   {v.Narration}";
            string tail = v.Status == VoucherStatus.Void ? $"\nVOID: {v.VoidReason}" : string.Empty;
            return head + "\n" + string.Join("\n", lines) + tail;
        }
    }

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnIncludeVoidChanged(bool value) => Refresh();

    public override void Refresh()
    {
        long? keep = Selected?.Id;
        Rows.Clear();
        string text = Search.Trim();
        IReadOnlyList<Voucher> found;
        if (VoucherNumber.TryParse(text, out _, out _, out _))
        {
            Voucher? one = _books.Vouchers.FindByNumber(text);
            found = one is null || (!IncludeVoid && one.Status == VoucherStatus.Void) ? Array.Empty<Voucher>() : new[] { one };
        }
        else
        {
            found = _books.Vouchers.List(new VoucherFilter(Text: text.Length == 0 ? null : text, IncludeVoid: IncludeVoid));
        }

        foreach (Voucher v in found.Reverse())
        {
            Rows.Add(new VoucherRow(
                v.Id,
                v.Number,
                DateInput.ToDisplay(v.Date),
                v.Narration,
                v.TotalDebit.ToDisplayString(),
                v.Status == VoucherStatus.Void ? "Void" : "Posted",
                v.Status == VoucherStatus.Void,
                v.Type is VoucherType.OPN or VoucherType.CLS));
        }

        Selected = Rows.FirstOrDefault(r => r.Id == keep);
    }

    private bool HasSelection() => Selected is not null;

    private bool CanChange() => Selected is { IsVoid: false, IsSystem: false };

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

    [RelayCommand(CanExecute = nameof(CanChange))]
    private void AskVoid()
    {
        if (Selected is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(VoidReason))
        {
            Fail("Enter a reason for deleting this voucher.");
            return;
        }

        ConfirmVoidText = $"Delete {Selected.Number} ({Selected.Amount})? It stays in the list as void, and balances are recalculated.";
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
