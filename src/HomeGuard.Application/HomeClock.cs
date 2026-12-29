namespace HomeGuard.Application;

/// <summary>
/// The calendar the household lives by. The server and everyone it reminds are in Riga, so
/// "today", the nightly run and the reminder hour all follow Riga time, whatever time zone
/// the container thinks it is in.
/// </summary>
public static class HomeClock
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Riga");

    /// <summary>When reminders go out.</summary>
    public static readonly TimeOnly ReminderTime = new(8, 0);

    public static DateOnly Today => DateAt(DateTimeOffset.UtcNow);

    public static DateOnly DateAt(DateTimeOffset moment)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, Zone).DateTime);

    /// <summary>The moment, in UTC, when local clocks show this date and time.</summary>
    public static DateTimeOffset At(DateOnly date, TimeOnly time)
        => new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time), Zone), TimeSpan.Zero);

    public static TimeSpan UntilMidnight(DateTimeOffset now)
        => At(DateAt(now).AddDays(1), TimeOnly.MinValue) - now;
}
