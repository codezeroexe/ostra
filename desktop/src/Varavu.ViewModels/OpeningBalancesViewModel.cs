using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Varavu.Core;
using Varavu.Core.Domain;
using Varavu.Core.Services;

namespace Varavu.ViewModels;

/// <summary>Opening balances (§5) for one fiscal year. Each saved row reposts the year's OPN voucher.</summary>
public sealed partial class OpeningBalancesViewModel : PageViewModel
{
    private readonly Books _books;

    public OpeningBalancesViewModel(Books books)
        : base("Opening balances")
    {
        _books = books;
        _yearLabel = FiscalYear.For(books.Clock.Today).Label;
    }

    public ObservableCollection<OpeningRowViewModel> Rows { get; } = new();

    public IReadOnlyList<Option<Side>> Sides => Options.Sides;

    [ObservableProperty]
    private string _yearLabel;

    [ObservableProperty]
    private string _totals = string.Empty;

    [ObservableProperty]
    private string _voucherInfo = string.Empty;

    public override void Refresh()
    {
        if (!FiscalYear.TryParseLabel(YearLabel, out FiscalYear fy))
        {
            Fail("Enter the year like 2026-27.");
            return;
        }

        OpeningSummary summary = _books.Openings.Summary(fy);
        var byAccount = summary.Balances.ToDictionary(b => b.AccountId);
        Rows.Clear();
        foreach (Account a in _books.Accounts.ListAccounts(includeInactive: false).Where(a => a.Code != ChartOfAccounts.CapitalCode))
        {
            byAccount.TryGetValue(a.Id, out OpeningBalance? b);
            Rows.Add(new OpeningRowViewModel(this, a, b));
        }

        ShowSummary(summary);
    }

    [RelayCommand]
    private void LoadYear() => Refresh();

    internal void SaveRow(OpeningRowViewModel row)
    {
        if (!FiscalYear.TryParseLabel(YearLabel, out FiscalYear fy))
        {
            Fail("Enter the year like 2026-27.");
            return;
        }

        Money amount = Money.Zero;
        if (!string.IsNullOrWhiteSpace(row.AmountText) && !Money.TryParse(row.AmountText, out amount))
        {
            Fail($"{row.Name}: \"{row.AmountText}\" is not an amount.");
            return;
        }

        OpeningSummary? summary = null;
        if (Try(() => summary = _books.Openings.Set(row.AccountId, fy, amount, row.Side.Value)))
        {
            row.MarkSaved(amount);
            ShowSummary(summary!);
            Ok(amount.IsZero
                ? $"Removed the opening balance of {row.Name}."
                : $"Saved {row.Name}: {amount.ToDisplayString()} {row.Side.Label}. Opening voucher is now {summary!.Voucher?.Number}.");
        }
    }

    private void ShowSummary(OpeningSummary s)
    {
        Money diff = s.DifferenceToCapital;
        string capital = diff.IsZero ? "nothing" : $"{diff.Abs().ToDisplayString()} {(diff.IsNegative ? "Dr" : "Cr")}";
        Totals = $"Debits {s.TotalDebit.ToDisplayString()}   Credits {s.TotalCredit.ToDisplayString()}   Capital (difference) {capital}";
        VoucherInfo = s.Voucher is null ? "No opening voucher yet." : $"Posted as {s.Voucher.Number} dated {DateInput.ToDisplay(s.Voucher.Date)}.";
    }
}

public sealed partial class OpeningRowViewModel : ObservableObject
{
    private readonly OpeningBalancesViewModel _owner;

    public OpeningRowViewModel(OpeningBalancesViewModel owner, Account account, OpeningBalance? balance)
    {
        _owner = owner;
        AccountId = account.Id;
        Code = account.Code;
        Name = account.Name;
        _amountText = balance is null ? string.Empty : balance.Amount.ToIndianString();
        _side = Options.Sides.First(s => s.Value == (balance?.Side ?? account.NormalSide));
        _savedText = _amountText;
        _savedSide = _side.Value;
    }

    public long AccountId { get; }

    public string Code { get; }

    public string Name { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _amountText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private Option<Side> _side;

    private string _savedText = string.Empty;
    private Side _savedSide;

    public bool IsDirty => AmountText != _savedText || Side.Value != _savedSide;

    [RelayCommand]
    private void Save() => _owner.SaveRow(this);

    internal void MarkSaved(Money amount)
    {
        AmountText = amount.IsZero ? string.Empty : amount.ToIndianString();
        _savedText = AmountText;
        _savedSide = Side.Value;
        OnPropertyChanged(nameof(IsDirty));
    }
}
