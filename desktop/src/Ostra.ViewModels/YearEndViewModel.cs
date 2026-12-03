using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

public sealed record YearEndRow(string Code, string Name, string Amount);

/// <summary>
/// Year-end close (spec §8): preview first, then one confirmation posts the closing and carry-forward
/// vouchers and locks the year. A closed year can be reopened with a reason.
/// </summary>
public sealed partial class YearEndViewModel : PageViewModel
{
    private readonly Books _books;
    private bool _confirmingReopen;

    public YearEndViewModel(Books books)
        : base("Close the year")
    {
        _books = books;
        _yearLabel = DefaultYear().Label;
    }

    public ObservableCollection<YearEndRow> IncomeAndExpense { get; } = new();

    public ObservableCollection<YearEndRow> CarryForward { get; } = new();

    [ObservableProperty]
    private string _yearLabel;

    /// <summary>The years offered in the picker, newest first.</summary>
    public IReadOnlyList<string> Years
    {
        get
        {
            int now = FiscalYear.For(_books.Clock.Today).StartYear;
            return Enumerable.Range(0, 10).Select(i => new FiscalYear(now - i).Label).ToList();
        }
    }

    /// <summary>The one figure that matters, in plain words.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHeadline))]
    private string _headline = string.Empty;

    [ObservableProperty]
    private string _headlineDetail = string.Empty;

    public bool HasHeadline => Headline.Length > 0;

    [ObservableProperty]
    private string _heading = "Close the year";

    /// <summary>Surplus or deficit and the new capital, in words.</summary>
    [ObservableProperty]
    private string _resultText = string.Empty;

    [ObservableProperty]
    private string _stateText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBlockedReason))]
    private string _blockedReason = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCloseCommand))]
    private bool _canClose;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskReopenCommand))]
    private bool _canReopen;

    [ObservableProperty]
    private string _reopenReason = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    private string _confirmText = string.Empty;

    public bool HasIncomeAndExpense => IncomeAndExpense.Count > 0;

    public bool HasCarryForward => CarryForward.Count > 0;

    public bool IsConfirming => ConfirmText.Length > 0;

    public bool HasBlockedReason => BlockedReason.Length > 0;

    public bool IsClosed { get; private set; }

    public bool ConfirmingReopen => _confirmingReopen;

    public string ConfirmTitle => _confirmingReopen ? $"Reopen {YearLabel}?" : $"Close {YearLabel}?";

    public string ConfirmButtonText => _confirmingReopen ? "Yes, reopen" : "Yes, close the year";

    private FiscalYear DefaultYear()
    {
        DateOnly today = _books.Clock.Today;
        FiscalYear current = FiscalYear.For(today);
        FiscalYearRecord? open = _books.Years.List().FirstOrDefault(y => !y.IsClosed && y.Year.End < today);
        return open?.Year ?? current.Previous;
    }

    public override void Refresh()
    {
        if (!FiscalYear.TryParseLabel(YearLabel, out FiscalYear fy))
        {
            Fail("Enter the financial year like 2026-27.");
            return;
        }

        YearEndPreview p = _books.YearEnd.Preview(fy);
        Heading = $"Closing financial year {fy.Label}";
        IncomeAndExpense.Clear();
        foreach (YearEndLine l in p.IncomeAndExpense)
        {
            IncomeAndExpense.Add(new YearEndRow(l.Account.Code, l.Account.Name, $"{l.Amount.ToDisplayString()} {Core.Export.Reporting.Word(l.Side)}"));
        }

        CarryForward.Clear();
        foreach (YearEndLine l in p.CarryForward)
        {
            CarryForward.Add(new YearEndRow(l.Account.Code, l.Account.Name, $"{l.Amount.ToDisplayString()} {Core.Export.Reporting.Word(l.Side)}"));
        }

        OnPropertyChanged(nameof(HasIncomeAndExpense));
        OnPropertyChanged(nameof(HasCarryForward));
        ResultText = p.IsClosed || !p.CanClose
            ? string.Empty
            : $"{(p.IsDeficit ? "Deficit" : "Surplus")} {p.Surplus.Abs().ToDisplayString()}. " +
              $"Capital goes from {p.CapitalBefore.ToDisplayString()} {Core.Export.Reporting.Word(p.CapitalBeforeSide)} to {p.CapitalAfter.ToDisplayString()} {Core.Export.Reporting.Word(p.CapitalAfterSide)}.";
        Headline = p.IsClosed || !p.CanClose
            ? string.Empty
            : p.IsDeficit
                ? $"You spent {p.Surplus.Abs().ToDisplayString()} more than you received"
                : $"You saved {p.Surplus.Abs().ToDisplayString()}";
        string Worth(Money amount, Side side) => (side == Side.Dr && !amount.IsZero ? "-" : string.Empty) + amount.ToDisplayString();
        HeadlineDetail = Headline.Length == 0
            ? string.Empty
            : $"Net worth goes from {Worth(p.CapitalBefore, p.CapitalBeforeSide)} to {Worth(p.CapitalAfter, p.CapitalAfterSide)}. " +
              $"{p.CarryForward.Count} balances move to {fy.Next.Label}.";
        StateText = p.IsClosed
            ? $"Closed. Closing entry {p.ClosingVoucher?.Number ?? "(none needed)"}, balances carried forward as {p.OpeningVoucher?.Number ?? "(none)"}."
            : p.CanClose ? "Open. Nothing is written until you confirm." : "Open.";
        BlockedReason = p.BlockedReason ?? string.Empty;
        CanClose = p.CanClose;
        CanReopen = p.CanReopen;
        IsClosed = p.IsClosed;
        OnPropertyChanged(nameof(IsClosed));
        OnPropertyChanged(nameof(IsBlank));
        OnPropertyChanged(nameof(HasFigures));
        OnPropertyChanged(nameof(EmptyBody));
        ConfirmText = string.Empty;
        _confirmingReopen = false;
        OnPropertyChanged(nameof(ConfirmButtonText));
        OnPropertyChanged(nameof(ConfirmTitle));
    }

    [RelayCommand]
    private void Show() => Refresh();

    [RelayCommand(CanExecute = nameof(CanClose))]
    private void AskClose()
    {
        if (!FiscalYear.TryParseLabel(YearLabel, out FiscalYear fy))
        {
            return;
        }

        YearEndPreview p = _books.YearEnd.Preview(fy);
        _confirmingReopen = false;
        OnPropertyChanged(nameof(ConfirmButtonText));
        OnPropertyChanged(nameof(ConfirmTitle));
        ConfirmText = $"This posts a closing entry dated {DateInput.ToDisplay(fy.End)} that moves the " +
            $"{(p.IsDeficit ? "deficit" : "surplus")} of {p.Surplus.Abs().ToDisplayString()} to Capital, brings {p.CarryForward.Count} balances " +
            $"forward on {DateInput.ToDisplay(fy.Next.Start)}, and locks {fy.Label}. You can reopen it later with a reason.";
    }

    [RelayCommand]
    private void ConfirmAction()
    {
        if (!FiscalYear.TryParseLabel(YearLabel, out FiscalYear fy))
        {
            return;
        }

        bool reopen = _confirmingReopen;
        ConfirmText = string.Empty;
        string reason = ReopenReason;
        if (reopen)
        {
            Apply(fy, reopen, reason);
            return;
        }

        Run(new BusyState($"Closing {fy.Label}", $"Carrying balances to {fy.Next.Label}.", "Closing…"), () => Apply(fy, reopen, reason));
    }

    private void Apply(FiscalYear fy, bool reopen, string reason)
    {
        bool ok = Try(() =>
        {
            if (reopen)
            {
                _books.YearEnd.Reopen(fy, reason);
            }
            else
            {
                _books.YearEnd.Close(fy);
            }
        });
        Refresh();
        if (ok)
        {
            ReopenReason = string.Empty;
            Ok(reopen ? $"{fy.Label} reopened. The closing and carry-forward entries are cancelled." : $"{fy.Label} closed.");
        }
    }

    [RelayCommand]
    private void CancelConfirm() => ConfirmText = string.Empty;

    [RelayCommand(CanExecute = nameof(CanReopen))]
    private void AskReopen()
    {
        if (string.IsNullOrWhiteSpace(ReopenReason))
        {
            Fail("Say why the year is being reopened. The reason is kept in the audit log.");
            return;
        }

        _confirmingReopen = true;
        OnPropertyChanged(nameof(ConfirmButtonText));
        OnPropertyChanged(nameof(ConfirmTitle));
        int later = FiscalYear.TryParseLabel(YearLabel, out FiscalYear fy) ? _books.YearEnd.NextYearVoucherCount(fy) : 0;
        string warning = later == 0
            ? string.Empty
            : $" {fy.Next.Label} already has {later} {(later == 1 ? "entry" : "entries")}. Until {YearLabel} is closed again, its starting balances are missing and its balances will be wrong.";
        ConfirmText = $"The closing entry and the carried-forward opening entry of the next year are cancelled, and {YearLabel} can be changed again.{warning} Close {YearLabel} again when you have finished.";
    }
}
