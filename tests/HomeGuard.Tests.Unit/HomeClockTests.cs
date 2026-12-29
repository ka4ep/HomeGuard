using System.Globalization;
using FluentAssertions;
using HomeGuard.Application;
using Xunit;

namespace HomeGuard.Tests.Unit;

public sealed class HomeClockTests
{
    [Theory]
    [InlineData("2027-01-14", "2027-01-14T06:00:00Z")]   // winter, UTC+2
    [InlineData("2027-07-14", "2027-07-14T05:00:00Z")]   // summer, UTC+3
    public void Reminders_go_out_at_eight_in_Riga_all_year(string date, string utc)
        => HomeClock.At(DateOnly.Parse(date, CultureInfo.InvariantCulture), HomeClock.ReminderTime)
            .Should().Be(DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture));

    [Fact]
    public void The_day_changes_at_midnight_in_Riga()
    {
        var lateEvening = new DateTimeOffset(2027, 1, 14, 22, 30, 0, TimeSpan.Zero);

        HomeClock.DateAt(lateEvening).Should().Be(new DateOnly(2027, 1, 15));
        HomeClock.UntilMidnight(lateEvening).Should().Be(TimeSpan.FromHours(23.5));
    }
}
