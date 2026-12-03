using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

public enum PlannerSection
{
    Due,
    Reminders,
    Loans,
    Recurring,
    Cards,
}

/// <summary>One line in a planner list. <see cref="Kind"/> says what <see cref="Id"/> points at.</summary>
public sealed record PlannerRow(
    string Kind,
    long Id,
    string Title,
    string Detail,
    string When,
    string Amount,
    bool IsOverdue,
    string MarkLabel,
    bool CanEntry,
    bool CanEdit,
    bool CanUndo = false)
{
    public bool CanMark => MarkLabel.Length > 0;
}

/// <summary>
/// Reminders, loan EMIs, recurring payments and credit-card bills. Each can be marked paid on its own,
/// or turned into a voucher draft that the user reviews and posts; posting that draft marks it paid.
/// </summary>
public sealed partial class PlannerViewModel : PageViewModel
{
    public const string KindReminder = "Reminder";
    public const string KindLoan = "EMI";
    public const string KindPayment = "Payment";
    public const string KindReceipt = "Receipt";
    public const string KindCard = "Card";
    public const string KindStatement = "Card bill";

    private readonly Books _books;
    private readonly Action<VoucherDraft, Action> _openEntry;
    private Dictionary<long, Loan> _loans = new();
    private Dictionary<long, RecurringItem> _recurring = new();
    private Dictionary<long, CreditCard> _cards = new();
    private Dictionary<long, CardStatement> _statements = new();
    private Dictionary<long, Reminder> _reminders = new();

    public PlannerViewModel(Books books, Action<VoucherDraft, Action> openEntry)
        : base("Bills and reminders")
    {
        _books = books;
        _openEntry = openEntry;
        _formFrequency = Frequencies[0];
        _cardFormKind = CardFormKinds[0];
        Refresh();
    }

    public IReadOnlyList<Option<PlannerSection>> Sections { get; } = new[]
    {
        new Option<PlannerSection>(PlannerSection.Due, "Due soon"),
        new Option<PlannerSection>(PlannerSection.Reminders, "Reminders"),
        new Option<PlannerSection>(PlannerSection.Loans, "Loans and EMI"),
        new Option<PlannerSection>(PlannerSection.Recurring, "Recurring"),
        new Option<PlannerSection>(PlannerSection.Cards, "Credit cards"),
    };

    public IReadOnlyList<Option<Frequency>> Frequencies { get; } =
        Enum.GetValues<Frequency>().Select(f => new Option<Frequency>(f, f.Label())).ToArray();

    public IReadOnlyList<string> CardFormKinds { get; } = new[] { "Add a statement", "Add a card" };

    public ObservableCollection<PlannerRow> Rows { get; } = new();

    public ObservableCollection<AccountOption> Accounts { get; } = new();

    public ObservableCollection<AccountOption> MoneyAccounts { get; } = new();

    public ObservableCollection<CreditCard> Cards { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Section), nameof(ShowsForm), nameof(ListSpan), nameof(ShowsPaidSoFar), nameof(ShowsCardKind), nameof(FormTitle), nameof(NameLabel), nameof(ShowsName),
        nameof(ShowsOther), nameof(OtherLabel), nameof(AmountLabel), nameof(ShowsSecondAmount), nameof(SecondAmountLabel), nameof(ShowsRate),
        nameof(ShowsFrequency), nameof(StartLabel), nameof(ShowsEnd), nameof(ShowsAccount), nameof(AccountLabel), nameof(ShowsReceipt),
        nameof(ShowsDays), nameof(ShowsCardPicker), nameof(ShowsAmount), nameof(ShowsStart), nameof(ShowsNotes), nameof(EmptyText),
        nameof(CanAdd), nameof(AddLabel), nameof(IsDueSection))]
    private Option<PlannerSection>? _selectedSection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(NameLabel), nameof(ShowsName), nameof(AmountLabel), nameof(ShowsSecondAmount), nameof(SecondAmountLabel),
        nameof(StartLabel), nameof(ShowsAccount), nameof(AccountLabel), nameof(ShowsDays), nameof(ShowsCardPicker), nameof(ShowsAmount), nameof(ShowsStart), nameof(ShowsNotes))]
    private string _cardFormKind;

    [ObservableProperty]
    private string _dueWithinDaysText = "30";

    [ObservableProperty]
    private AccountOption? _payFrom;

    [ObservableProperty]
    private string _payAmountText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(ShowsPaidSoFar))]
    private long? _editingId;

    [ObservableProperty]
    private string _formPaidSoFar = string.Empty;

    [ObservableProperty]
    private string _formName = string.Empty;

    [ObservableProperty]
    private string _formOther = string.Empty;

    [ObservableProperty]
    private string _formAmount = string.Empty;

    [ObservableProperty]
    private string _formSecondAmount = string.Empty;

    [ObservableProperty]
    private string _formRate = string.Empty;

    [ObservableProperty]
    private Option<Frequency> _formFrequency;

    [ObservableProperty]
    private string _formStart = string.Empty;

    [ObservableProperty]
    private string _formEnd = string.Empty;

    [ObservableProperty]
    private AccountOption? _formAccount;

    [ObservableProperty]
    private bool _formIsReceipt;

    [ObservableProperty]
    private string _formNotes = string.Empty;

    [ObservableProperty]
    private string _formStatementDay = string.Empty;

    [ObservableProperty]
    private string _formDueDay = string.Empty;

    [ObservableProperty]
    private CreditCard? _formCard;

    public PlannerSection Section => SelectedSection?.Value ?? PlannerSection.Due;

    private bool IsStatementForm => Section == PlannerSection.Cards && CardFormKind == CardFormKinds[0];

    public bool ShowsForm => IsFormOpen && Section != PlannerSection.Due;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsForm), nameof(ListSpan))]
    private bool _isFormOpen;

    public bool CanAdd => Section != PlannerSection.Due;

    public bool IsDueSection => Section == PlannerSection.Due;

    public string AddLabel => Section switch
    {
        PlannerSection.Reminders => "Add reminder",
        PlannerSection.Loans => "Add loan",
        PlannerSection.Recurring => "Add recurring",
        PlannerSection.Cards => "Add card or statement",
        _ => string.Empty,
    };

    [RelayCommand]
    private void OpenAdd()
    {
        Ok(string.Empty);
        ClearForm();
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        ClearForm();
    }

    // ---- Dialogs ----------------------------------------------------------

    /// <summary>The item the payment dialog is open for.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPaying), nameof(PayTitle))]
    private PlannerRow? _paying;

    [ObservableProperty]
    private string _payDateText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeleting), nameof(DeleteTitle))]
    private PlannerRow? _deleting;

    public bool IsPaying => Paying is not null;

    public string PayTitle => Paying is null ? string.Empty : $"{Paying.Title.Trim()}: {Paying.MarkLabel.ToLowerInvariant()}";

    public bool IsDeleting => Deleting is not null;

    public string DeleteTitle => Deleting is null ? string.Empty : $"Delete {Deleting.Title.Trim()}?";

    /// <summary>The row's one button: payments ask how much and from where, reminders are simply ticked.</summary>
    [RelayCommand]
    private void Act(PlannerRow? row)
    {
        if (row is null || !row.CanMark)
        {
            return;
        }

        if (row.Kind == KindReminder)
        {
            Mark(row);
            return;
        }

        OpenPay(row);
    }

    [RelayCommand]
    private void OpenPay(PlannerRow? row)
    {
        if (row is null)
        {
            return;
        }

        Ok(string.Empty);
        PayAmountText = string.Empty;
        PayDateText = DateInput.ToDisplay(_books.Clock.Today);
        Paying = row;
    }

    [RelayCommand]
    private void ClosePay()
    {
        Paying = null;
        PayAmountText = PayDateText = string.Empty;
    }

    [RelayCommand]
    private void AskDelete(PlannerRow? row) => Deleting = row;

    [RelayCommand]
    private void CancelDelete() => Deleting = null;

    [RelayCommand]
    private void ConfirmDelete()
    {
        PlannerRow? row = Deleting;
        Deleting = null;
        Delete(row);
    }

    private DateOnly PayDate()
    {
        DateOnly today = _books.Clock.Today;
        if (string.IsNullOrWhiteSpace(PayDateText))
        {
            return today;
        }

        return DateInput.TryParse(PayDateText, today, out DateOnly d) ? d : throw new MasterDataException("Enter the date as dd/mm/yyyy.");
    }

    /// <summary>The list spans the form's column when there is no form.</summary>
    public int ListSpan => ShowsForm ? 1 : 2;

    /// <summary>For a loan already running: how many EMIs were paid before it was added here.</summary>
    public bool ShowsPaidSoFar => Section == PlannerSection.Loans && EditingId is null;

    public bool ShowsCardKind => Section == PlannerSection.Cards && EditingId is null;

    public bool ShowsName => !IsStatementForm;

    public bool ShowsOther => Section is PlannerSection.Reminders or PlannerSection.Loans;

    public bool ShowsAmount => Section != PlannerSection.Cards || IsStatementForm;

    public bool ShowsSecondAmount => Section is PlannerSection.Loans or PlannerSection.Cards;

    public bool ShowsRate => Section == PlannerSection.Loans;

    public bool ShowsFrequency => Section is PlannerSection.Loans or PlannerSection.Recurring;

    public bool ShowsStart => Section != PlannerSection.Cards || IsStatementForm;

    public bool ShowsEnd => Section is PlannerSection.Loans or PlannerSection.Recurring;

    public bool ShowsAccount => Section is PlannerSection.Loans or PlannerSection.Recurring || (Section == PlannerSection.Cards && !IsStatementForm);

    public bool ShowsReceipt => Section == PlannerSection.Recurring;

    public bool ShowsDays => Section == PlannerSection.Cards && !IsStatementForm;

    public bool ShowsCardPicker => IsStatementForm;

    public bool ShowsNotes => !IsStatementForm;

    public string FormTitle => Section switch
    {
        PlannerSection.Reminders => EditingId is null ? "New reminder" : "Edit reminder",
        PlannerSection.Loans => EditingId is null ? "New loan" : "Edit loan",
        PlannerSection.Recurring => EditingId is null ? "New recurring item" : "Edit recurring item",
        PlannerSection.Cards => IsStatementForm ? (EditingId is null ? "New card statement" : "Edit card statement") : EditingId is null ? "New credit card" : "Edit credit card",
        _ => string.Empty,
    };

    public string NameLabel => Section switch
    {
        PlannerSection.Reminders => "What to do",
        PlannerSection.Loans => "Loan name",
        PlannerSection.Cards => "Card name",
        _ => "Name",
    };

    public string OtherLabel => Section == PlannerSection.Loans ? "Lender" : "Category";

    public string AmountLabel => Section switch
    {
        PlannerSection.Reminders => "Amount (optional)",
        PlannerSection.Loans => "EMI",
        PlannerSection.Cards => "Total due",
        _ => "Amount",
    };

    public string SecondAmountLabel => Section switch
    {
        PlannerSection.Loans => "Loan amount",
        PlannerSection.Cards => IsStatementForm ? "Minimum due" : "Credit limit (optional)",
        _ => string.Empty,
    };

    public string StartLabel => Section switch
    {
        PlannerSection.Reminders => "Due date",
        PlannerSection.Loans => "First EMI date",
        PlannerSection.Cards => "Statement date",
        _ => "First due date",
    };

    public string AccountLabel => Section switch
    {
        PlannerSection.Loans => "Loan account (for entries)",
        PlannerSection.Cards => "Card account (for entries)",
        _ => "Category account (for entries)",
    };

    public string EmptyText => Section switch
    {
        PlannerSection.Due => "Nothing due in this window.",
        PlannerSection.Reminders => "No reminders yet. Use Add reminder.",
        PlannerSection.Loans => "No loans yet. Use Add loan.",
        PlannerSection.Recurring => "No recurring payments yet. Use Add recurring.",
        _ => "No cards yet. Add a card first, then its statements.",
    };

    public bool HasRows => Rows.Count > 0;

    /// <summary>Items due within the window, for the dashboard: overdue first.</summary>
    public IReadOnlyList<DueItem> DueSoon(int days = 7) => _books.Trackers.Due(_books.Clock.Today.AddDays(days));

    public override void Refresh()
    {
        SelectedSection ??= Sections[0];
        LoadAccounts();
        Reload();
    }

    partial void OnSelectedSectionChanged(Option<PlannerSection>? value)
    {
        IsFormOpen = false;
        Paying = Deleting = null;
        ClearForm();
        Reload();
    }

    partial void OnCardFormKindChanged(string value) => ClearForm(keepKind: true);

    partial void OnDueWithinDaysTextChanged(string value)
    {
        if (Section == PlannerSection.Due)
        {
            Reload();
        }
    }

    private void LoadAccounts()
    {
        long? keepPay = PayFrom?.Id;
        long? keepForm = FormAccount?.Id;
        Accounts.Clear();
        MoneyAccounts.Clear();
        foreach (Account a in _books.Accounts.ListAccounts(includeInactive: false).OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var option = AccountOption.From(a, _books.Accounts.IsCashOrBank(a));
            Accounts.Add(option);
            if (option.IsCashOrBank)
            {
                MoneyAccounts.Add(option);
            }
        }

        PayFrom = MoneyAccounts.FirstOrDefault(a => a.Id == keepPay) ?? MoneyAccounts.FirstOrDefault(a => a.Code != "1001") ?? MoneyAccounts.FirstOrDefault();
        FormAccount = Accounts.FirstOrDefault(a => a.Id == keepForm);
    }

    private void Reload()
    {
        Trackers t = _books.Trackers;
        DateOnly today = _books.Clock.Today;
        _reminders = t.ListReminders().ToDictionary(r => r.Id);
        _loans = t.ListLoans().ToDictionary(l => l.Id);
        _recurring = t.ListRecurring().ToDictionary(i => i.Id);
        _cards = t.ListCards().ToDictionary(c => c.Id);
        _statements = t.ListStatements().ToDictionary(s => s.Id);
        long? keepCard = FormCard?.Id;
        Cards.Clear();
        foreach (CreditCard c in _cards.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            Cards.Add(c);
        }

        FormCard = Cards.FirstOrDefault(c => c.Id == keepCard) ?? Cards.FirstOrDefault();

        Rows.Clear();
        IEnumerable<PlannerRow> rows = Section switch
        {
            PlannerSection.Due => DueRows(today),
            PlannerSection.Reminders => _reminders.Values.OrderBy(r => r.IsDone).ThenBy(r => r.DueDate).Select(r => new PlannerRow(
                KindReminder, r.Id, r.Title, JoinParts(r.Category, r.IsDone ? "Done" : null), When(r.DueDate, today),
                r.Amount?.ToDisplayString() ?? string.Empty, !r.IsDone && r.DueDate < today, r.IsDone ? "Not done" : "Done", !r.IsDone, true)),
            PlannerSection.Loans => _loans.Values.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Select(l => new PlannerRow(
                KindLoan, l.Id, l.Name,
                JoinParts(l.Lender, $"{l.InstalmentsPaid} of {l.InstalmentsTotal} paid", $"{l.AmountLeft.ToDisplayString()} left", l.RateText.Length > 0 ? l.RateText + " a year" : null),
                l.NextDue is DateOnly d ? When(d, today) : "Paid off", l.Emi.ToDisplayString(), l.NextDue < today,
                l.NextDue is null ? string.Empty : "Paid", l.NextDue is not null, true, l.InstalmentsPaid > 0)),
            PlannerSection.Recurring => _recurring.Values.OrderBy(i => i.NextDue ?? DateOnly.MaxValue).Select(i => new PlannerRow(
                i.IsReceipt ? KindReceipt : KindPayment, i.Id, i.Name, JoinParts(i.IsReceipt ? "Money in" : "Money out", i.Frequency.Label()),
                i.NextDue is DateOnly d ? When(d, today) : "Ended", i.Amount.ToDisplayString(), i.NextDue < today,
                i.NextDue is null ? string.Empty : i.IsReceipt ? "Received" : "Paid", i.NextDue is not null, true)),
            _ => CardRows(today),
        };

        foreach (PlannerRow r in rows)
        {
            Rows.Add(r);
        }

        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(EmptyText));
        BlankChanged();
    }

    private IEnumerable<PlannerRow> DueRows(DateOnly today)
    {
        int days = int.TryParse(DueWithinDaysText, out int n) && n >= 0 ? Math.Min(n, 3660) : 30;
        foreach (DueItem item in _books.Trackers.Due(today.AddDays(days)))
        {
            string mark = item.Kind switch
            {
                "Reminder" => "Done",
                "Receipt" => "Received",
                _ => "Paid",
            };
            string kind = item.Kind switch
            {
                "Reminder" => KindReminder,
                "EMI" => KindLoan,
                "Receipt" => KindReceipt,
                "Card" => KindStatement,
                _ => KindPayment,
            };
            yield return new PlannerRow(kind, item.SourceId, item.Title, kind, When(item.DueDate, today), item.Amount?.ToDisplayString() ?? string.Empty,
                item.IsOverdue(today), mark, true, false);
        }
    }

    private IEnumerable<PlannerRow> CardRows(DateOnly today)
    {
        foreach (CreditCard c in _cards.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            Money owed = _statements.Values.Where(s => s.CardId == c.Id).Aggregate(Money.Zero, (sum, s) => sum + s.Outstanding);
            yield return new PlannerRow(KindCard, c.Id, c.Name,
                JoinParts($"Statement on the {Ordinal(c.StatementDay)}", $"due on the {Ordinal(c.DueDay)}", c.Limit is Money lim ? "limit " + lim.ToDisplayString() : null),
                string.Empty, owed.IsZero ? string.Empty : owed.ToDisplayString() + " owed", false, string.Empty, false, true);
            foreach (CardStatement s in _statements.Values.Where(s => s.CardId == c.Id).OrderByDescending(s => s.StatementDate).Take(6))
            {
                bool open = !s.Outstanding.IsZero;
                yield return new PlannerRow(KindStatement, s.Id, "    Statement " + DateInput.ToDisplay(s.StatementDate),
                    JoinParts(s.Status, "minimum " + s.MinDue.ToDisplayString(), s.Paid.IsZero ? null : "paid " + s.Paid.ToDisplayString()),
                    open ? When(s.DueDate, today) : "Due " + DateInput.ToDisplay(s.DueDate), s.TotalDue.ToDisplayString(), open && s.DueDate < today,
                    open ? "Paid" : string.Empty, open, true);
            }
        }
    }

    private static string When(DateOnly date, DateOnly today)
    {
        int days = date.DayNumber - today.DayNumber;
        string text = DateInput.ToDisplay(date);
        return days switch
        {
            0 => text + " (today)",
            1 => text + " (tomorrow)",
            < 0 => text + $" ({-days} days late)",
            <= 14 => text + $" (in {days} days)",
            _ => text,
        };
    }

    private static string JoinParts(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static string Ordinal(int day) => day + (day % 100 is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private Money? PayAmount()
    {
        if (string.IsNullOrWhiteSpace(PayAmountText))
        {
            return null;
        }

        return Money.TryParse(PayAmountText, out Money m) && m > Money.Zero
            ? m
            : throw new MasterDataException("Enter the amount paid, or leave it blank for the full amount.");
    }

    // ---- Row actions ------------------------------------------------------

    /// <summary>Marks the item paid or done, without making an accounting entry.</summary>
    [RelayCommand]
    private void Mark(PlannerRow? row)
    {
        if (row is null || !row.CanMark)
        {
            return;
        }

        if (Try(() =>
            {
                DateOnly today = PayDate();
                Trackers t = _books.Trackers;
                switch (row.Kind)
                {
                    case KindReminder:
                        t.SetReminderDone(row.Id, !(_reminders.TryGetValue(row.Id, out Reminder? r) && r.IsDone));
                        break;
                    case KindLoan:
                        t.RecordLoanPayment(row.Id, today, PayAmount());
                        break;
                    case KindPayment or KindReceipt:
                        t.RecordRecurring(row.Id, today, PayAmount());
                        break;
                    case KindStatement:
                        t.PayStatement(row.Id, PayAmount() ?? _statements[row.Id].Outstanding);
                        break;
                }
            }))
        {
            Ok($"{row.Title.Trim()}: marked {row.MarkLabel.ToLowerInvariant()}. No entry was made in the books.");
            ClosePay();
            Reload();
        }
    }

    /// <summary>Opens a voucher draft for the item. Posting the draft marks the item paid.</summary>
    [RelayCommand]
    private void MakeEntry(PlannerRow? row)
    {
        if (row is null || !row.CanEntry)
        {
            return;
        }

        if (PayFrom is null)
        {
            Fail("Choose the bank or cash account it was paid from.");
            return;
        }

        DateOnly today = _books.Clock.Today;
        if (!Try(() => today = PayDate()))
        {
            return;
        }

        long from = PayFrom.Id;
        VoucherDraft? draft = null;
        Action? onPosted = null;
        Trackers t = _books.Trackers;
        if (!Try(() =>
            {
                Money? amount = PayAmount();
                switch (row.Kind)
                {
                    case KindReminder:
                        // A reminder names no account, so the category is left for the user to choose.
                        Reminder reminder = _reminders[row.Id];
                        Money due = amount ?? reminder.Amount ?? Money.Zero;
                        draft = VoucherDraft.New(VoucherType.PMT, today, reminder.Title, DraftLine.Dr(0, due), DraftLine.Cr(from, due, PaymentMode.Bank));
                        onPosted = () => t.SetReminderDone(row.Id, true);
                        break;
                    case KindLoan:
                        Loan loan = _loans[row.Id];
                        draft = Trackers.DraftFor(amount is Money a ? loan with { Emi = a } : loan, from, today);
                        onPosted = () => t.RecordLoanPayment(row.Id, today, amount);
                        break;
                    case KindPayment or KindReceipt:
                        RecurringItem item = _recurring[row.Id];
                        draft = Trackers.DraftFor(amount is Money b ? item with { Amount = b } : item, from, today);
                        onPosted = () => t.RecordRecurring(row.Id, today, amount);
                        break;
                    case KindStatement:
                        CardStatement s = _statements[row.Id];
                        CreditCard card = _cards[s.CardId];
                        long cardAccount = card.AccountId ?? throw new MasterDataException($"Choose the ledger account for {card.Name} first (edit the card).");
                        Money pay = amount ?? s.Outstanding;
                        draft = Trackers.DraftFor(s, cardAccount, from, today, pay);
                        onPosted = () => t.PayStatement(row.Id, pay);
                        break;
                }
            }) || draft is null)
        {
            return;
        }

        ClosePay();
        _openEntry(draft, () =>
        {
            onPosted!();
            Reload();
        });
    }

    [RelayCommand]
    private void Edit(PlannerRow? row)
    {
        if (row is null || !row.CanEdit)
        {
            return;
        }

        ClearForm();
        IsFormOpen = true;
        EditingId = row.Id;
        switch (row.Kind)
        {
            case KindReminder:
                Reminder r = _reminders[row.Id];
                FormName = r.Title;
                FormOther = r.Category;
                FormAmount = r.Amount?.ToIndianString() ?? string.Empty;
                FormStart = DateInput.ToDisplay(r.DueDate);
                FormNotes = r.Notes;
                break;
            case KindLoan:
                Loan l = _loans[row.Id];
                FormName = l.Name;
                FormOther = l.Lender;
                FormAmount = l.Emi.ToIndianString();
                FormSecondAmount = l.Principal.ToIndianString();
                FormRate = l.AnnualRateBasisPoints is int bp ? (bp / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
                FormFrequency = Frequencies.First(f => f.Value == l.Frequency);
                FormStart = DateInput.ToDisplay(l.Start);
                FormEnd = DateInput.ToDisplay(l.End);
                FormAccount = Accounts.FirstOrDefault(a => a.Id == l.AccountId);
                FormNotes = l.Notes;
                break;
            case KindPayment or KindReceipt:
                RecurringItem i = _recurring[row.Id];
                FormName = i.Name;
                FormIsReceipt = i.IsReceipt;
                FormAmount = i.Amount.ToIndianString();
                FormFrequency = Frequencies.First(f => f.Value == i.Frequency);
                FormStart = DateInput.ToDisplay(i.Start);
                FormEnd = i.End is DateOnly e ? DateInput.ToDisplay(e) : string.Empty;
                FormAccount = Accounts.FirstOrDefault(a => a.Id == i.AccountId);
                FormNotes = i.Notes;
                break;
            case KindStatement:
                CardStatement s = _statements[row.Id];
                CardFormKind = CardFormKinds[0];
                EditingId = row.Id;
                FormCard = Cards.FirstOrDefault(c => c.Id == s.CardId);
                FormStart = DateInput.ToDisplay(s.StatementDate);
                FormAmount = s.TotalDue.ToIndianString();
                FormSecondAmount = s.MinDue.ToIndianString();
                break;
            case KindCard:
                CardFormKind = CardFormKinds[1];
                EditingId = row.Id;
                CreditCard c = _cards[row.Id];
                FormName = c.Name;
                FormStatementDay = c.StatementDay.ToString(System.Globalization.CultureInfo.InvariantCulture);
                FormDueDay = c.DueDay.ToString(System.Globalization.CultureInfo.InvariantCulture);
                FormSecondAmount = c.Limit?.ToIndianString() ?? string.Empty;
                FormAccount = Accounts.FirstOrDefault(a => a.Id == c.AccountId);
                FormNotes = c.Notes;
                break;
        }

        OnPropertyChanged(nameof(ShowsCardKind));
    }

    /// <summary>Takes back the latest instalment, for one recorded by mistake. Entries in the books are not touched.</summary>
    [RelayCommand]
    private void Undo(PlannerRow? row)
    {
        if (row is null || !row.CanUndo)
        {
            return;
        }

        if (Try(() => _books.Trackers.UndoLastLoanPayment(row.Id)))
        {
            Ok($"{row.Title}: the last instalment is marked unpaid again. Entries already posted in the books are not touched.");
            Reload();
        }
    }

    [RelayCommand]
    private void Delete(PlannerRow? row)
    {
        if (row is null)
        {
            return;
        }

        if (Try(() =>
            {
                Trackers t = _books.Trackers;
                switch (row.Kind)
                {
                    case KindReminder: t.DeleteReminder(row.Id); break;
                    case KindLoan: t.DeleteLoan(row.Id); break;
                    case KindPayment or KindReceipt: t.DeleteRecurring(row.Id); break;
                    case KindCard: t.DeleteCard(row.Id); break;
                    case KindStatement: t.DeleteStatement(row.Id); break;
                }
            }))
        {
            Ok($"Deleted {row.Title.Trim()}. Entries already posted in the books are not touched.");
            if (EditingId == row.Id)
            {
                ClearForm();
            }

            Reload();
        }
    }

    // ---- Form -------------------------------------------------------------

    [RelayCommand]
    private void ClearForm() => ClearForm(keepKind: false);

    private void ClearForm(bool keepKind)
    {
        EditingId = null;
        FormPaidSoFar = FormName = FormOther = FormAmount = FormSecondAmount = FormRate = FormEnd = FormNotes = FormStatementDay = FormDueDay = string.Empty;
        FormStart = DateInput.ToDisplay(_books.Clock.Today);
        FormFrequency = Frequencies.First(f => f.Value == Frequency.Monthly);
        FormAccount = null;
        FormIsReceipt = false;
        if (!keepKind)
        {
            CardFormKind = CardFormKinds[0];
        }

        OnPropertyChanged(nameof(ShowsCardKind));
    }

    [RelayCommand]
    private void Save()
    {
        string? saved = null;
        if (!Try(() => saved = SaveForm()))
        {
            return;
        }

        Ok(saved!);
        ClearForm(keepKind: true);
        IsFormOpen = false;
        Reload();
    }

    private string SaveForm()
    {
        Trackers t = _books.Trackers;
        DateOnly today = _books.Clock.Today;
        DateOnly Date(string text, string what) =>
            DateInput.TryParse(text, today, out DateOnly d) ? d : throw new MasterDataException($"Enter {what} as dd/mm/yyyy.");
        Money Amount(string text, string what) =>
            Money.TryParse(text, out Money m) && m > Money.Zero ? m : throw new MasterDataException($"Enter {what}.");
        Money? Optional(string text, string what) =>
            string.IsNullOrWhiteSpace(text) ? null : Amount(text, what);
        int Day(string text, string what) =>
            int.TryParse(text, out int d) && d is >= 1 and <= 31 ? d : throw new MasterDataException($"Enter {what} as a day of the month, 1 to 31.");

        switch (Section)
        {
            case PlannerSection.Reminders:
                Reminder r = t.SaveReminder(EditingId, FormName, Date(FormStart, "the due date"), Optional(FormAmount, "the amount, or leave it blank"), FormOther, FormNotes);
                return $"Saved reminder {r.Title}, due {DateInput.ToDisplay(r.DueDate)}.";
            case PlannerSection.Loans:
                int? rate = null;
                if (!string.IsNullOrWhiteSpace(FormRate))
                {
                    rate = decimal.TryParse(FormRate.Trim().TrimEnd('%'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal pct) && pct is >= 0 and < 100
                        ? (int)Math.Round(pct * 100)
                        : throw new MasterDataException("Enter the interest rate as a percentage, for example 9.5.");
                }

                int paidSoFar = 0;
                if (EditingId is null && !string.IsNullOrWhiteSpace(FormPaidSoFar)
                    && (!int.TryParse(FormPaidSoFar, out paidSoFar) || paidSoFar < 0))
                {
                    throw new MasterDataException("Enter how many EMIs were already paid, or leave it blank.");
                }

                Loan l = t.SaveLoan(EditingId, FormName, FormOther, Amount(FormSecondAmount, "the loan amount"), Amount(FormAmount, "the EMI"), rate,
                    FormFrequency.Value, Date(FormStart, "the first EMI date"), Date(FormEnd, "the last EMI date"), FormAccount?.Id, FormNotes);
                if (paidSoFar > l.InstalmentsTotal)
                {
                    t.DeleteLoan(l.Id);
                    throw new MasterDataException($"The loan has only {l.InstalmentsTotal} instalments.");
                }

                for (int k = 0; k < paidSoFar && l.NextDue is DateOnly next; k++)
                {
                    l = t.RecordLoanPayment(l.Id, next);
                }

                return $"Saved loan {l.Name}: {l.InstalmentsPaid} of {l.InstalmentsTotal} instalments of {l.Emi.ToDisplayString()} paid.";
            case PlannerSection.Recurring:
                DateOnly? end = string.IsNullOrWhiteSpace(FormEnd) ? null : Date(FormEnd, "the end date");
                RecurringItem i = t.SaveRecurring(EditingId, FormName, FormIsReceipt, Amount(FormAmount, "the amount"), FormFrequency.Value,
                    Date(FormStart, "the first due date"), end, FormAccount?.Id, FormNotes);
                return $"Saved {i.Name}, {i.Frequency.Label().ToLowerInvariant()}.";
            case PlannerSection.Cards when IsStatementForm:
                CreditCard card = FormCard ?? throw new MasterDataException("Add the card first, then its statements.");
                DateOnly statementDate = Date(FormStart, "the statement date");
                Money total = Amount(FormAmount, "the total due");
                Money min = string.IsNullOrWhiteSpace(FormSecondAmount) ? total : Amount(FormSecondAmount, "the minimum due");
                CardStatement? before = EditingId is long sid ? _statements[sid] : null;
                // A due date already on the statement stays unless its date or card changes.
                DateOnly dueDate = before is not null && before.CardId == card.Id && before.StatementDate == statementDate
                    ? before.DueDate
                    : Trackers.DueAfter(statementDate, card.DueDay);
                CardStatement s = before is null
                    ? t.AddStatement(card.Id, statementDate, dueDate, total, min)
                    : t.UpdateStatement(before.Id, card.Id, statementDate, dueDate, total, min);
                return $"{(before is null ? "Added" : "Saved")} the {card.Name} statement: {s.TotalDue.ToDisplayString()} due {DateInput.ToDisplay(s.DueDate)}.";
            case PlannerSection.Cards:
                CreditCard c = t.SaveCard(EditingId, FormName, Day(FormStatementDay, "the statement day"), Day(FormDueDay, "the due day"),
                    Optional(FormSecondAmount, "the credit limit, or leave it blank"), FormAccount?.Id, FormNotes);
                return $"Saved card {c.Name}.";
            default:
                return string.Empty;
        }
    }
}
