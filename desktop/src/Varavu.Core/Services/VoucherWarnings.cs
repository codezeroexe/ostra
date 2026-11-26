using Varavu.Core.Domain;

namespace Varavu.Core.Services;

/// <summary>
/// Soft checks shown before posting. None of these block a voucher (requirements §4.3 rules out
/// restricting accounts by category); they catch the usual slips a banker would query.
/// </summary>
public sealed class VoucherWarnings
{
    private readonly ChartOfAccounts _accounts;
    private readonly FiscalYears _years;
    private readonly Ledger _ledger;

    public VoucherWarnings(ChartOfAccounts accounts, FiscalYears years, Ledger ledger)
    {
        _accounts = accounts;
        _years = years;
        _ledger = ledger;
    }

    /// <param name="today">The person's today, for the date checks.</param>
    /// <param name="replacingId">When editing, the voucher being replaced: its lines are left out of the cash check.</param>
    public IReadOnlyList<string> For(VoucherDraft draft, DateOnly today, long? replacingId = null)
    {
        var warnings = new List<string>();

        // Dates (F5): another financial year, or well into the future.
        FiscalYear current = FiscalYear.For(today);
        FiscalYear target = FiscalYear.For(draft.Date);
        if (target != current)
        {
            warnings.Add($"The date {DateInput.ToDisplay(draft.Date)} is in FY {target.Label}, not the current year {current.Label}.");
        }

        int ahead = draft.Date.DayNumber - today.DayNumber;
        if (ahead > 30)
        {
            warnings.Add($"The date is {ahead} days in the future.");
        }

        var accounts = draft.Lines
            .Select(l => l.AccountId)
            .Distinct()
            .Select(id => _accounts.FindAccount(id))
            .OfType<Account>()
            .ToDictionary(a => a.Id);
        bool IsMoney(long id) => accounts.TryGetValue(id, out Account? a) && _accounts.IsCashOrBank(a);
        bool IsMoneyOrCard(long id) => accounts.TryGetValue(id, out Account? a) && (_accounts.IsCashOrBank(a) || _accounts.IsCard(a));

        // Voucher type conventions (F13).
        switch (draft.Type)
        {
            case VoucherType.PMT when !draft.Lines.Any(l => !l.Credit.IsZero && IsMoneyOrCard(l.AccountId)):
                warnings.Add("A payment usually credits a cash, bank or card account. None of the credit lines is one.");
                break;
            case VoucherType.RCT when !draft.Lines.Any(l => !l.Debit.IsZero && IsMoney(l.AccountId)):
                warnings.Add("A receipt usually debits a cash or bank account. None of the debit lines is one.");
                break;
            case VoucherType.CTR when draft.Lines.Any(l => !IsMoney(l.AccountId)):
                warnings.Add("Contra is for moving money between cash and bank accounts only. Use a journal for other accounts.");
                break;
        }

        // Cash or bank going into credit (F14). Accounts whose normal side is Cr (overdrafts) are left alone.
        FiscalYearRecord? fy = _years.Find(target);
        foreach (Account a in accounts.Values.Where(a => _accounts.IsCashOrBank(a) && a.NormalSide == Side.Dr))
        {
            // As on the voucher's own date (N3), and only when this entry is what tips the account into credit (N8).
            Money before = fy is null ? Money.Zero : _ledger.Balance(a.Id, fy.Id, draft.Date).Net;
            if (replacingId is not null && fy is not null)
            {
                before -= _ledger.MovementIn(replacingId.Value, a.Id, draft.Date);
            }

            Money after = draft.Lines.Where(l => l.AccountId == a.Id).Aggregate(before, (s, l) => s + l.Debit - l.Credit);
            if (after.IsNegative && !before.IsNegative)
            {
                warnings.Add($"{a.Name} would go into credit: {after.Abs().ToDisplayString()} Cr. Check the account, or a receipt may be missing.");
            }
        }

        return warnings;
    }
}
