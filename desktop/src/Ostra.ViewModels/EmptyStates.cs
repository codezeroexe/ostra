using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core.Domain;
using Ostra.Core.Export;

namespace Ostra.ViewModels;

// What each list says when it has nothing to show: what is empty, what to do next, and one action when there is one.

public sealed partial class DashboardViewModel
{
    public bool IsFirstRun => IsEmpty && ViewYear is null;

    public bool IsEmptyYear => IsEmpty && ViewYear is not null;

    public string EmptyYearTitle => $"Nothing in {ViewYear?.Label}";
}

public sealed partial class VoucherListViewModel
{
    public bool IsBlank => Rows.Count == 0;

    private bool IsFiltered => Search.Trim().Length > 0 || TypeFilter.Value is not null || HasDateFilter;

    public string EmptyTitle => IsFiltered ? "No entries match" : "No entries yet";

    public string EmptyBody
    {
        get
        {
            if (!IsFiltered)
            {
                return "Money you spend or receive is listed here.";
            }

            string what = Search.Trim().Length > 0 ? $"Nothing for \"{Search.Trim()}\"" : "Nothing";
            return what + (HasDateFilter ? " between these dates." : " with these filters.");
        }
    }

    public bool ShowsClearFilters => IsBlank && IsFiltered;

    public bool ShowsFirstEntry => IsBlank && !IsFiltered;

    [RelayCommand]
    private void ClearFilters()
    {
        Search = string.Empty;
        TypeFilter = TypeFilters[0];
        ClearDates();
    }

    private void BlankChanged()
    {
        OnPropertyChanged(nameof(IsBlank));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyBody));
        OnPropertyChanged(nameof(ShowsClearFilters));
        OnPropertyChanged(nameof(ShowsFirstEntry));
    }
}

public sealed partial class PhoneInboxViewModel
{
    public bool HasPhone { get; private set; }

    public bool ShowsNothingWaiting => !HasRows && HasPhone;

    public bool ShowsNoPhone => !HasRows && !HasPhone;

    private void BlankChanged()
    {
        HasPhone = _books.Phones.Devices().Count > 0;
        OnPropertyChanged(nameof(ShowsNothingWaiting));
        OnPropertyChanged(nameof(ShowsNoPhone));
    }
}

public sealed partial class ReportsViewModel
{
    /// <summary>A report with no entries and no amounts in it.</summary>
    public bool IsBlank => Document is { } d
        && !d.Rows.Any(r => r.VoucherId is not null || r.AccountId is not null)
        && !d.Rows.Any(r => r.Cells.Any(c => c.Number is not null and not 0m));

    public string EmptyBody => ShowsFrom ? $"There are no entries between {FromText} and {ToText}." : $"There are no entries up to {ToText}.";

    [RelayCommand]
    private void WholeYear()
    {
        DateOnly today = _books.Clock.Today;
        FiscalYear year = DateInput.TryParse(ToText, today, out DateOnly to) ? FiscalYear.For(to) : FiscalYear.For(today);
        FromText = DateInput.ToDisplay(year.Start);
        ToText = DateInput.ToDisplay(year.End);
    }

    partial void OnDocumentChanged(ReportDocument? value)
    {
        OnPropertyChanged(nameof(IsBlank));
        OnPropertyChanged(nameof(EmptyBody));
    }
}

public sealed partial class PlannerViewModel
{
    public string EmptyTitle => Section switch
    {
        PlannerSection.Due => "Nothing due",
        PlannerSection.Reminders => "No reminders yet",
        PlannerSection.Loans => "No loans yet",
        PlannerSection.Recurring => "No recurring payments yet",
        _ => "No cards yet",
    };

    public string EmptyBody => Section == PlannerSection.Due
        ? $"No bills fall due in the next {(int.TryParse(DueWithinDaysText, out int n) && n >= 0 ? n : 30)} days."
        : "Add one and Ostra reminds you before each payment.";

    public bool ShowsAddInEmpty => Section != PlannerSection.Due;

    private void BlankChanged()
    {
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyBody));
        OnPropertyChanged(nameof(ShowsAddInEmpty));
    }
}

public sealed partial class BudgetsViewModel
{
    public bool IsBlank => !HasRows;

    public string EmptyTitle => Month.Value is int m
        ? $"No budget for {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m)}"
        : $"No budget for {Year?.Label}";
}

public sealed partial class AccountsViewModel
{
    public bool IsBlank => Rows.Count == 0;
}

public sealed partial class GroupsViewModel
{
    /// <summary>The chosen category holds no accounts.</summary>
    public bool ShowsNoAccounts => Selected is { Accounts: 0 };
}

public sealed partial class OpeningBalancesViewModel
{
    public bool IsBlank => VoucherInfo == "Nothing entered yet.";

    partial void OnVoucherInfoChanged(string value) => OnPropertyChanged(nameof(IsBlank));

    public string EmptyBody => FiscalYear.TryParseLabel(YearLabel, out FiscalYear fy)
        ? $"Type what each account held on {DateInput.ToDisplay(fy.Start)}. Leave the others blank."
        : "Type what each account held at the start of the year. Leave the others blank.";
}

public sealed partial class YearEndViewModel
{
    public bool IsBlank => !HasIncomeAndExpense && !HasCarryForward && !IsClosed;

    public bool HasFigures => !IsBlank;

    public string EmptyBody => $"{YearLabel} has no entries.";
}

public sealed partial class AuditViewModel
{
    public bool IsBlank => !HasRows;

    [RelayCommand]
    private void Last30Days()
    {
        DateOnly today = _books.Clock.Today;
        FromText = DateInput.ToDisplay(today.AddDays(-29));
        ToText = DateInput.ToDisplay(today);
    }

    partial void OnHasRowsChanged(bool value) => OnPropertyChanged(nameof(IsBlank));
}

public sealed partial class CommandPaletteViewModel
{
    public bool IsBlank => Items.Count == 0;

    public string EmptyTitle => $"No match for \"{Query.Trim()}\"";
}
