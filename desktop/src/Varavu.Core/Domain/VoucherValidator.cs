namespace Varavu.Core.Domain;

/// <summary>
/// The posting rules. The one accounting rule is that a voucher balances; accounts are not
/// restricted to a side by their category (requirements §4.3), so refunds and reversals post freely.
/// </summary>
public static class VoucherValidator
{
    /// <param name="allowInactive">
    /// True for vouchers the app generates (opening, closing): a deactivated account may still
    /// carry a balance that has to be brought forward.
    /// </param>
    public static IReadOnlyList<ValidationError> Validate(VoucherDraft draft, Func<long, Account?> findAccount, bool allowInactive = false)
    {
        var errors = new List<ValidationError>();

        if (draft.Lines.Count < 2)
        {
            errors.Add(new ValidationError("Lines", "A voucher needs at least two lines."));
        }

        for (int i = 0; i < draft.Lines.Count; i++)
        {
            DraftLine line = draft.Lines[i];

            if (line.Debit.IsNegative || line.Credit.IsNegative)
            {
                errors.Add(new ValidationError("Amount", "Amounts cannot be negative.", i));
            }
            else if (line.Debit.IsZero && line.Credit.IsZero)
            {
                errors.Add(new ValidationError("Amount", "Enter a debit or a credit amount.", i));
            }
            else if (!line.Debit.IsZero && !line.Credit.IsZero)
            {
                errors.Add(new ValidationError("Amount", "A line can have a debit or a credit, not both.", i));
            }

            Account? account = findAccount(line.AccountId);
            if (account is null)
            {
                errors.Add(new ValidationError("Account", "Choose an account.", i));
            }
            else if (!account.IsActive && !allowInactive)
            {
                errors.Add(new ValidationError("Account", $"{account.Name} is deactivated. Reactivate it to post to it.", i));
            }
        }

        Money dr = draft.TotalDebit;
        Money cr = draft.TotalCredit;
        if (dr != cr)
        {
            Money diff = (dr - cr).Abs();
            string heavier = dr > cr ? "Debits" : "Credits";
            errors.Add(new ValidationError(
                "Total",
                $"Debits ({dr.ToDisplayString()}) and credits ({cr.ToDisplayString()}) do not match. {heavier} are higher by {diff.ToDisplayString()}."));
        }
        else if (dr.IsZero && draft.Lines.Count >= 2)
        {
            errors.Add(new ValidationError("Total", "The voucher total is zero."));
        }

        return errors;
    }
}
