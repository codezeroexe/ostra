using CommunityToolkit.Mvvm.ComponentModel;
using Varavu.Core.Domain;

namespace Varavu.ViewModels;

/// <summary>
/// One row of the voucher grid. Amounts are text so the person can type freely; a bad amount is
/// reported on its own cell as soon as it is typed (§13: error messages identify the field).
/// </summary>
public sealed partial class EntryLineViewModel : ObservableObject
{
    private readonly Func<AccountOption?, string>? _balanceOf;

    public EntryLineViewModel(Func<AccountOption?, string>? balanceOf = null)
    {
        _balanceOf = balanceOf;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BalanceText), nameof(IsBlank))]
    private AccountOption? _account;

    /// <summary>The text typed into the account picker, kept so a half-typed name is not lost.</summary>
    [ObservableProperty]
    private string _accountSearch = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Debit), nameof(DebitError), nameof(HasDebitError), nameof(ParseError), nameof(IsBlank))]
    private string _debitText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Credit), nameof(CreditError), nameof(HasCreditError), nameof(ParseError), nameof(IsBlank))]
    private string _creditText = string.Empty;

    /// <summary>The single amount of quick payment / receipt entry.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Amount), nameof(AmountError), nameof(HasAmountError), nameof(ParseError), nameof(IsBlank))]
    private string _amountText = string.Empty;

    [ObservableProperty]
    private Option<PaymentMode?> _paymentMode = Options.PaymentModes[0];

    [ObservableProperty]
    private string _reference = string.Empty;

    public Money Debit => Money.TryParse(DebitText, out Money m) ? m : Money.Zero;

    public Money Credit => Money.TryParse(CreditText, out Money m) ? m : Money.Zero;

    public Money Amount => Money.TryParse(AmountText, out Money m) ? m : Money.Zero;

    /// <summary>The account's current balance, shown beside the picker as Tally shows "Cur Bal".</summary>
    public string BalanceText => Account is null || _balanceOf is null ? string.Empty : _balanceOf(Account);

    public bool IsBlank =>
        Account is null && string.IsNullOrWhiteSpace(DebitText) && string.IsNullOrWhiteSpace(CreditText) && string.IsNullOrWhiteSpace(AmountText);

    public string? DebitError => ErrorFor(DebitText);

    public string? CreditError => ErrorFor(CreditText);

    public string? AmountError => ErrorFor(AmountText);

    public bool HasDebitError => DebitError is not null;

    public bool HasCreditError => CreditError is not null;

    public bool HasAmountError => AmountError is not null;

    /// <summary>The first problem with what was typed in this row, or null.</summary>
    public string? ParseError => AmountError ?? DebitError ?? CreditError;

    /// <summary>Re-reads the balance, for when a voucher posts and balances move.</summary>
    public void RefreshBalance() => OnPropertyChanged(nameof(BalanceText));

    private static string? ErrorFor(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || Money.TryParse(text, out Money m) && !m.IsNegative)
        {
            return null;
        }

        return Money.TryParse(text, out _)
            ? $"\"{text.Trim()}\" is negative. Enter a positive amount."
            : $"\"{text.Trim()}\" is not an amount. Use digits, for example 1,250.50.";
    }
}
