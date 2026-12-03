using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Export;

namespace Ostra.ViewModels;

public enum ReportKind
{
    TrialBalance,
    Ledger,
    IncomeExpenditure,
    AssetsLiabilities,
    Enquiry,
}

/// <summary>An account with a tick box, for the ledger enquiry's account list.</summary>
public sealed partial class SelectableAccount : ObservableObject
{
    public SelectableAccount(AccountOption account, Action changed)
    {
        Account = account;
        _changed = changed;
    }

    private readonly Action _changed;

    public AccountOption Account { get; }

    public string Label => Account.Label;

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value) => _changed();
}

/// <summary>
/// Reports (requirements §8): Trial Balance, GL extract, Income and Expenditure, Assets and Liabilities and the
/// ledger enquiry, each exportable to PDF and Excel. Clicking an account opens its ledger; clicking an entry opens the voucher.
/// </summary>
public sealed partial class ReportsViewModel : PageViewModel
{
    private readonly Books _books;
    private readonly Action<string> _openVoucher;
    private bool _loading;

    public ReportsViewModel(Books books, Action<string> openVoucher)
        : base("Reports")
    {
        _books = books;
        _openVoucher = openVoucher;
        _kind = Kinds[0];
        SetYear(FiscalYear.For(books.Clock.Today), toToday: true);
    }

    public IReadOnlyList<Option<ReportKind>> Kinds { get; } = new[]
    {
        new Option<ReportKind>(ReportKind.TrialBalance, "Trial balance"),
        new Option<ReportKind>(ReportKind.Ledger, "Ledger"),
        new Option<ReportKind>(ReportKind.IncomeExpenditure, "Income and expenditure"),
        new Option<ReportKind>(ReportKind.AssetsLiabilities, "Assets and liabilities"),
        new Option<ReportKind>(ReportKind.Enquiry, "Ledger enquiry"),
    };

    public ObservableCollection<AccountOption> Accounts { get; } = new();

    public ObservableCollection<SelectableAccount> EnquiryAccounts { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAccount), nameof(ShowsAccounts), nameof(ShowsFrom), nameof(ShowsSearch), nameof(ShowsClosingToggle), nameof(ToLabel), nameof(Hint))]
    private Option<ReportKind> _kind;

    [ObservableProperty]
    private string _fromText = string.Empty;

    [ObservableProperty]
    private string _toText = string.Empty;

    [ObservableProperty]
    private AccountOption? _account;

    [ObservableProperty]
    private string _search = string.Empty;

    /// <summary>The report on screen, or null when the inputs are not complete.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocument))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private ReportDocument? _document;

    public bool HasDocument => Document is not null;

    public bool ShowsAccount => Kind.Value == ReportKind.Ledger;

    public bool ShowsAccounts => Kind.Value == ReportKind.Enquiry;

    public bool ShowsClosingToggle => Kind.Value == ReportKind.TrialBalance;

    /// <summary>Include the year-end closing entries in the trial balance.</summary>
    [ObservableProperty]
    private bool _showClosing;

    partial void OnShowClosingChanged(bool value) => Run();

    public bool ShowsFrom => Kind.Value != ReportKind.AssetsLiabilities;

    public bool ShowsSearch => Kind.Value is ReportKind.Ledger or ReportKind.Enquiry;

    public string ToLabel => ShowsFrom ? "To" : "As at";

    public string Hint => Kind.Value switch
    {
        ReportKind.TrialBalance => "Click an account to open its ledger.",
        ReportKind.Ledger => "Click an entry to open it in Entries.",
        ReportKind.Enquiry => "Tick one or more accounts. Click an entry to open it.",
        _ => "Click an account to open its ledger.",
    };

    public override void Refresh()
    {
        _loading = true;
        long? keep = Account?.Id;
        var ticked = EnquiryAccounts.Where(a => a.IsSelected).Select(a => a.Account.Id).ToHashSet();
        Accounts.Clear();
        EnquiryAccounts.Clear();
        foreach (Account a in _books.Accounts.ListAccounts().OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var option = AccountOption.From(a, _books.Accounts.IsCashOrBank(a));
            Accounts.Add(option);
            EnquiryAccounts.Add(new SelectableAccount(option, Run) { IsSelected = ticked.Contains(a.Id) });
        }

        Account = Accounts.FirstOrDefault(a => a.Id == keep) ?? Accounts.FirstOrDefault(a => a.IsCashOrBank) ?? Accounts.FirstOrDefault();
        _loading = false;
        Run();
    }

    partial void OnKindChanged(Option<ReportKind> value) => Run();

    partial void OnFromTextChanged(string value) => Run();

    partial void OnToTextChanged(string value) => Run();

    partial void OnAccountChanged(AccountOption? value) => Run();

    partial void OnSearchChanged(string value) => Run();

    [RelayCommand]
    private void ThisYear() => SetYear(FiscalYear.For(_books.Clock.Today), toToday: false);

    [RelayCommand]
    private void LastYear() => SetYear(FiscalYear.For(_books.Clock.Today).Previous, toToday: false);

    internal void SetYear(FiscalYear fy, bool toToday)
    {
        _loading = true;
        FromText = DateInput.ToDisplay(fy.Start);
        DateOnly today = _books.Clock.Today;
        ToText = DateInput.ToDisplay(toToday && fy.Contains(today) ? today : fy.End);
        _loading = false;
        Run();
    }

    /// <summary>Builds the selected report from the inputs. Errors show in the status line, and the table clears.</summary>
    public void Run()
    {
        if (_loading)
        {
            return;
        }

        DateOnly today = _books.Clock.Today;
        if (!DateInput.TryParse(ToText, today, out DateOnly to) || (ShowsFrom && !DateInput.TryParse(FromText, today, out _)))
        {
            Document = null;
            Fail("Enter dates as dd/mm/yyyy.");
            return;
        }

        DateInput.TryParse(FromText, today, out DateOnly from);
        DateTime now = DateTime.Now;
        ReportDocument? doc = null;
        bool ok = Try(() => doc = Kind.Value switch
        {
            ReportKind.TrialBalance => Reporting.From(_books.Reports.TrialBalance(from, to, ShowClosing), now),
            ReportKind.Ledger => Account is null ? null : Reporting.From(_books.Reports.Extract(Account.Id, from, to, Search), now),
            ReportKind.IncomeExpenditure => Reporting.From(_books.Reports.IncomeAndExpenditure(from, to), now),
            ReportKind.AssetsLiabilities => Reporting.From(_books.Reports.AssetsAndLiabilities(to), now),
            _ => EnquiryAccounts.Any(a => a.IsSelected)
                ? Reporting.FromEnquiry(_books.Reports.Enquiry(EnquiryAccounts.Where(a => a.IsSelected).Select(a => a.Account.Id).ToList(), from, to, Search), from, to, now)
                : null,
        });
        Document = ok ? doc : null;
        if (ok)
        {
            Ok(doc is null ? (ShowsAccounts ? "Tick at least one account." : "Choose an account.") : doc.Note ?? $"{doc.Title}, {doc.Period}.");
            if (doc?.Note is not null)
            {
                Fail(doc.Note);
            }
        }
    }

    /// <summary>A row was clicked: an account opens its ledger for the same dates, an entry opens in Entries.</summary>
    public void Open(ReportRow row)
    {
        if (row.VoucherId is long voucherId)
        {
            _openVoucher(_books.Vouchers.Get(voucherId).Number);
            return;
        }

        if (row.AccountId is long accountId && Accounts.FirstOrDefault(a => a.Id == accountId) is AccountOption option)
        {
            if (Kind.Value == ReportKind.AssetsLiabilities)
            {
                // A balance-sheet line opens the ledger from the start of that year to the same date.
                if (DateInput.TryParse(ToText, _books.Clock.Today, out DateOnly asOf))
                {
                    _loading = true;
                    FromText = DateInput.ToDisplay(FiscalYear.For(asOf).Start);
                    _loading = false;
                }
            }

            _loading = true;
            Search = string.Empty;
            Account = option;
            _loading = false;
            Kind = Kinds.Single(k => k.Value == ReportKind.Ledger);
        }
    }

    /// <summary>A file name for the export, for example "Trial Balance 01-04-2026 to 26-11-2026.pdf".</summary>
    public string SuggestFileName(string extension)
    {
        string title = Document?.Title.Replace(':', ' ') ?? "Report";
        string dates = (ShowsFrom ? FromText + " to " : "as at ") + ToText;
        string name = $"{title} {dates}".Replace('/', '-');
        return string.Concat(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))) + extension;
    }

    /// <summary>The window asks where to save, then calls this. The file type comes from the extension (.pdf or .xlsx).</summary>
    [RelayCommand(CanExecute = nameof(HasDocument))]
    private void Export(string? path)
    {
        if (Document is null || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        bool pdf = path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        ReportDocument doc = Document;
        Run(new BusyState(pdf ? "Making the PDF" : "Making the Excel file", "This takes a few seconds.", "Exporting…"), () =>
        {
            try
            {
                if (pdf)
                {
                    Exporters.ToPdf(doc, path);
                }
                else
                {
                    Exporters.ToExcel(doc, path);
                }

                Ok($"Saved {Path.GetFileName(path)}.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Fail(new Problem("The file was not saved", "It may be open in another program. Close it and try again.", "Try again", () => Export(path)), ex.Message);
            }
        });
    }
}
