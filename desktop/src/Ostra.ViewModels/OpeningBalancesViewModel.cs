using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

/// <summary>
/// Opening balances (§5) as a statement of affairs: assets and liabilities in groups with
/// subtotals. Amounts are typed as a draft; one "Post opening balances" action shows a summary,
/// asks for confirmation, and posts a single OPN voucher. When the books begin part-way through a
/// year, year-to-date income and expense can be brought in too.
/// </summary>
public sealed partial class OpeningBalancesViewModel : PageViewModel
{
    private readonly Books _books;

    private readonly Action? _openYearEnd;

    public OpeningBalancesViewModel(Books books, Action? openYearEnd = null)
        : base("Starting balances")
    {
        _books = books;
        _openYearEnd = openYearEnd;
        _yearLabel = FiscalYear.For(books.Clock.Today).Label;
        _booksBeginText = DateInput.ToDisplay(books.Openings.OpeningDate(FiscalYear.For(books.Clock.Today)));
    }

    public ObservableCollection<OpeningGroupViewModel> Groups { get; } = new();

    /// <summary>The years offered in the picker: the last ten, this one, and the next.</summary>
    public IReadOnlyList<string> Years
    {
        get
        {
            int now = FiscalYear.For(_books.Clock.Today).StartYear;
            return Enumerable.Range(now - 10, 12).Select(y => new FiscalYear(y).Label).ToList();
        }
    }

    /// <summary>Carried forward balances come from closing the year before, so they cannot be typed over.</summary>
    [ObservableProperty]
    private bool _isCarriedForward;

    /// <summary>Why Post is greyed out, or empty.</summary>
    [ObservableProperty]
    private string _postHint = string.Empty;

    [RelayCommand]
    private void OpenYearEnd() => _openYearEnd?.Invoke();

    /// <summary>The date box applies when it loses focus, so an unchanged date must do nothing.</summary>
    public void ApplyBooksBegin()
    {
        if (TryYear(out FiscalYear fy) && BooksBeginText.Trim() != DateInput.ToDisplay(_books.Openings.OpeningDate(fy)))
        {
            SetBooksBeginCommand.Execute(null);
        }
    }

    public IReadOnlyList<Option<Side>> Sides => Options.OpeningSides;

    [ObservableProperty]
    private string _yearLabel;

    /// <summary>"Balances as on": the day the books begin. 1 April, or a later day in the first year.</summary>
    [ObservableProperty]
    private string _booksBeginText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Totals))]
    private string _debitTotal = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Totals))]
    private string _creditTotal = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Totals))]
    private string _netWorth = string.Empty;

    public string Totals => $"You have {DebitTotal}   You owe {CreditTotal}   Net worth {NetWorth}";

    [ObservableProperty]
    private string _voucherInfo = string.Empty;

    [ObservableProperty]
    private string _heading = "Starting balances";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    private string _confirmText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskPostCommand))]
    private bool _canPost;

    public bool IsConfirming => ConfirmText.Length > 0;

    public override void Refresh()
    {
        if (!TryYear(out FiscalYear fy))
        {
            return;
        }

        OpeningSummary summary = _books.Openings.Summary(fy);
        BooksBeginText = DateInput.ToDisplay(summary.OpeningDate);
        Heading = $"Starting balances as on {DateInput.ToDisplay(summary.OpeningDate)}";
        var byAccount = summary.Balances.ToDictionary(b => b.AccountId);

        // A carried forward year has no typed amounts: they are the lines of the opening entry.
        if (summary.CarriedForward && summary.Voucher is Voucher carried)
        {
            byAccount = carried.Lines.GroupBy(l => l.AccountId).ToDictionary(g => g.Key, g =>
            {
                long net = g.Sum(l => l.Debit.Paise - l.Credit.Paise);
                return new OpeningBalance(g.Key, 0, new Money(Math.Abs(net)), net < 0 ? Side.Cr : Side.Dr);
            });
        }
        var groupsById = _books.Accounts.ListGroups().ToDictionary(g => g.Id);
        bool incomeExpense = _books.Openings.AllowsIncomeAndExpense(fy);

        // Top-level group name for each account, so "Cash and bank" sits under "Assets".
        string TopName(long groupId)
        {
            AccountGroup g = groupsById[groupId];
            while (g.ParentId is long p)
            {
                g = groupsById[p];
            }

            return g.Name;
        }

        Groups.Clear();
        IEnumerable<Core.Domain.Account> accounts = _books.Accounts.ListAccounts()
            .Where(a => a.Code != ChartOfAccounts.CapitalCode)
            .Where(a => a.IsActive || byAccount.ContainsKey(a.Id));
        foreach (IGrouping<long, Core.Domain.Account> byGroup in accounts.GroupBy(a => a.GroupId).OrderBy(g => groupsById[g.Key].SortOrder))
        {
            AccountGroup group = groupsById[byGroup.Key];
            bool isIncomeExpense = group.Nature is GroupNature.Income or GroupNature.Expense;
            if (isIncomeExpense && !incomeExpense)
            {
                continue;
            }

            string title = isIncomeExpense
                ? $"{TopName(group.Id)}: {group.Name} (since {DateInput.ToDisplay(fy.Start)})"
                : $"{TopName(group.Id)}: {group.Name}";
            var rows = byGroup
                .Select(a =>
                {
                    byAccount.TryGetValue(a.Id, out OpeningBalance? b);
                    return new OpeningRowViewModel(this, a, b);
                })
                .ToList();
            Groups.Add(new OpeningGroupViewModel(title, rows));
        }

        ShowSummary(summary);
    }

    private bool TryYear(out FiscalYear fy)
    {
        if (FiscalYear.TryParseLabel(YearLabel, out fy))
        {
            return true;
        }

        Fail("Enter the financial year like 2026-27.");
        return false;
    }

    [RelayCommand]
    private void LoadYear() => Refresh();

    /// <summary>Sets the day the books begin ("balances as on"). Allowed until vouchers exist before it.</summary>
    [RelayCommand]
    private void SetBooksBegin()
    {
        if (!DateInput.TryParse(BooksBeginText, _books.Clock.Today, out DateOnly date))
        {
            Fail("Balances as on: use dd/mm/yyyy, for example 01/04/2026.");
            return;
        }

        if (Try(() => _books.Openings.SetBooksBegin(date)))
        {
            YearLabel = FiscalYear.For(date).Label;
            Refresh();
            Ok($"The books begin on {DateInput.ToDisplay(date)}. Enter the balances as on that day, then post them.");
        }
    }

    /// <summary>Step 1: check every amount, save the draft, and show the summary for confirmation.</summary>
    [RelayCommand(CanExecute = nameof(CanPost))]
    private void AskPost()
    {
        if (!TryYear(out FiscalYear fy))
        {
            return;
        }

        var rows = Groups.SelectMany(g => g.Rows).ToList();
        OpeningRowViewModel? bad = rows.FirstOrDefault(r => r.AmountError is not null);
        if (bad is not null)
        {
            Fail($"{bad.Name}: {bad.AmountError}");
            return;
        }

        foreach (OpeningRowViewModel row in rows.Where(r => r.IsDirty))
        {
            Money amount = Money.TryParse(row.AmountText, out Money m) ? m : Money.Zero;
            if (!Try(() => _books.Openings.Set(row.AccountId, fy, amount, row.Side.Value)))
            {
                return;
            }

            row.MarkSaved();
        }

        OpeningSummary s = _books.Openings.Summary(fy);
        ShowSummary(s);
        if (!s.HasUnpostedChanges)
        {
            Ok("Nothing has changed since the starting balances were posted.");
            return;
        }

        Money diff = s.DifferenceToCapital;
        // Capital takes the other side: more owned than owed gives a positive net worth.
        string capital = diff.IsZero ? "nothing" : (diff.IsNegative ? "−" : string.Empty) + diff.Abs().ToDisplayString();
        string replaces = s.Voucher is null ? string.Empty : $" This replaces {s.Voucher.Number}, which is marked cancelled.";
        ConfirmText = $"Post starting balances as on {DateInput.ToDisplay(s.OpeningDate)}: you have {s.TotalDebit.ToDisplayString()}, you owe {s.TotalCredit.ToDisplayString()}, " +
            $"net worth {capital}.{replaces}";
    }

    /// <summary>Step 2: post one OPN voucher.</summary>
    [RelayCommand]
    private void ConfirmPost()
    {
        ConfirmText = string.Empty;
        if (!TryYear(out FiscalYear fy))
        {
            return;
        }

        OpeningSummary? s = null;
        if (Try(() => s = _books.Openings.Post(fy)))
        {
            ShowSummary(s!);
            Ok(s!.Voucher is null ? "No starting balances to post." : $"Posted {s.Voucher.Number} dated {DateInput.ToDisplay(s.Voucher.Date)}.");
        }
    }

    [RelayCommand]
    private void CancelPost() => ConfirmText = string.Empty;

    internal void RowChanged()
    {
        ConfirmText = string.Empty;
        UpdateSubtotals();
    }

    private void UpdateSubtotals()
    {
        foreach (OpeningGroupViewModel g in Groups)
        {
            g.UpdateSubtotal();
        }

        // Totals follow what is typed, so they never disagree with the subtotals (N4).
        Money dr = Money.Zero;
        Money cr = Money.Zero;
        foreach (OpeningRowViewModel r in Groups.SelectMany(g => g.Rows).Where(r => r.AmountError is null))
        {
            Money signed = r.Signed;
            if (signed.IsNegative)
            {
                cr += -signed;
            }
            else
            {
                dr += signed;
            }
        }

        Money diff = dr - cr;
        DebitTotal = dr.ToDisplayString();
        CreditTotal = cr.ToDisplayString();
        NetWorth = $"{(diff.IsNegative ? "-" : string.Empty)}{diff.Abs().ToDisplayString()}";

        bool carried = TryYear(out FiscalYear year) && _books.Openings.Summary(year).CarriedForward;
        CanPost = !carried && (Groups.SelectMany(g => g.Rows).Any(r => r.IsDirty)
            || (TryYear(out FiscalYear fy) && _books.Openings.Summary(fy).HasUnpostedChanges));
        IsCarriedForward = carried;
        PostHint = CanPost || carried ? string.Empty : "Nothing new to post. Type or change an amount first.";
    }

    private void ShowSummary(OpeningSummary s)
    {
        VoucherInfo = (s.Voucher, s.HasUnpostedChanges) switch
        {
            (Voucher v, _) when s.CarriedForward => $"Carried forward from closing {s.Year.Previous.Label}, as {v.Number}. To change these, reopen {s.Year.Previous.Label}.",
            (null, false) => "Nothing entered yet.",
            (null, true) => "Draft saved. Not posted yet.",
            (Voucher v, true) => $"Last posted as {v.Number}. Changes since then are not posted yet.",
            (Voucher v, false) => $"Posted as {v.Number} dated {DateInput.ToDisplay(v.Date)}.",
        };
        OnPropertyChanged(nameof(EmptyBody));
        UpdateSubtotals();
    }
}

public sealed class OpeningGroupViewModel : ObservableObject
{
    private string _subtotal = string.Empty;

    public OpeningGroupViewModel(string title, IReadOnlyList<OpeningRowViewModel> rows)
    {
        Title = title;
        Rows = rows;
        UpdateSubtotal();
    }

    public string Title { get; }

    public IReadOnlyList<OpeningRowViewModel> Rows { get; }

    /// <summary>Net of the group's typed amounts, as "You have ₹1,00,000.00".</summary>
    public string Subtotal
    {
        get => _subtotal;
        private set => SetProperty(ref _subtotal, value);
    }

    internal void UpdateSubtotal()
    {
        Money net = Rows.Where(row => !row.HasAmountError).Aggregate(Money.Zero, (sum, row) => sum + row.Signed);
        Subtotal = net.IsZero ? string.Empty : $"{(net.IsNegative ? "You owe" : "You have")} {net.Abs().ToDisplayString()}";
    }
}

public sealed partial class OpeningRowViewModel : ObservableObject
{
    private readonly OpeningBalancesViewModel _owner;
    private string _savedText;
    private Side _savedSide;

    public OpeningRowViewModel(OpeningBalancesViewModel owner, Core.Domain.Account account, OpeningBalance? balance)
    {
        _owner = owner;
        AccountId = account.Id;
        Code = account.Code;
        Name = account.IsActive ? account.Name : $"{account.Name} (inactive)";
        _amountText = balance is null ? string.Empty : balance.Amount.ToIndianString();
        _side = Options.OpeningSides.First(s => s.Value == (balance?.Side ?? account.NormalSide));
        _savedText = _amountText;
        _savedSide = _side.Value;
    }

    public long AccountId { get; }

    public string Code { get; }

    public string Name { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty), nameof(AmountError), nameof(HasAmountError), nameof(Signed), nameof(AutomationName))]
    private string _amountText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty), nameof(Signed))]
    private Option<Side> _side;

    public string AutomationName => $"Opening balance of {Name}";

    public string SideAutomationName => $"Balance side for {Name}";

    /// <summary>The side follows the account; this is the override, for an overdraft and the like.</summary>
    [RelayCommand]
    private void FlipSide() => Side = Options.OpeningSides.First(s => s.Value != Side.Value);

    public bool IsDirty => AmountText.Trim() != _savedText.Trim() || Side.Value != _savedSide;

    public string? AmountError =>
        string.IsNullOrWhiteSpace(AmountText) || Money.TryParse(AmountText, out Money m) && !m.IsNegative
            ? null
            : $"\"{AmountText.Trim()}\" is not an amount. Use digits, for example 1,25,000.";

    public bool HasAmountError => AmountError is not null;

    /// <summary>Debit positive, credit negative.</summary>
    public Money Signed =>
        Money.TryParse(AmountText, out Money m) ? (Side.Value == Core.Domain.Side.Dr ? m : -m) : Money.Zero;

    partial void OnAmountTextChanged(string value) => _owner.RowChanged();

    partial void OnSideChanged(Option<Side> value) => _owner.RowChanged();

    internal void MarkSaved()
    {
        AmountText = Money.TryParse(AmountText, out Money m) && !m.IsZero ? m.ToIndianString() : string.Empty;
        _savedText = AmountText;
        _savedSide = Side.Value;
        OnPropertyChanged(nameof(IsDirty));
    }
}
