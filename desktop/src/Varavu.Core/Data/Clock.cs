namespace Varavu.Core.Data;

public interface IClock
{
    DateTime UtcNow { get; }

    /// <summary>Today in India (IST, UTC+5:30), which decides the default voucher date and fiscal year.</summary>
    DateOnly Today => DateOnly.FromDateTime(UtcNow.AddHours(5).AddMinutes(30));
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();

    private SystemClock()
    {
    }

    public DateTime UtcNow => DateTime.UtcNow;
}

public sealed class FixedClock : IClock
{
    public FixedClock(DateTime utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTime UtcNow { get; set; }
}
