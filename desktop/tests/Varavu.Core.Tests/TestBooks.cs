using Varavu.Core.Data;
using Varavu.Core.Domain;

namespace Varavu.Core.Tests;

internal static class TestBooks
{
    // 26 Nov 2026, 10:00 UTC: fiscal year 2026-27.
    public static Books Create() => Books.OpenInMemory(new FixedClock(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)));

    public static long Id(this Books books, string code) => books.Accounts.FindAccountByCode(code)!.Id;

    public static Money Rs(decimal rupees) => Money.FromRupees(rupees);

    public static readonly DateOnly Nov26 = new(2026, 11, 26);
}
