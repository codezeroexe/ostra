using Varavu.Core.Domain;

namespace Varavu.ViewModels;

public sealed record AccountOption(long Id, string Code, string Name, bool IsActive, bool IsCashOrBank = false)
{
    public string Label => $"{Code}  {Name}";

    public override string ToString() => Label;

    public static AccountOption From(Account a, bool isCashOrBank = false) => new(a.Id, a.Code, a.Name, a.IsActive, isCashOrBank);

    /// <summary>
    /// The account picker's filter: the text matches the start of the code or the start of any
    /// word in the name, so "groc", "Gro", "5102" and "cash" all find what a person expects.
    /// </summary>
    public static bool Matches(string? search, object? item)
    {
        if (item is not AccountOption a)
        {
            return false;
        }

        string text = (search ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (a.Label.Equals(text, StringComparison.OrdinalIgnoreCase) || a.Code.StartsWith(text, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string[] typed = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] words = a.Name.Split(new[] { ' ', '/', '-', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        return typed.All(t => words.Any(w => w.StartsWith(t, StringComparison.OrdinalIgnoreCase)));
    }
}
