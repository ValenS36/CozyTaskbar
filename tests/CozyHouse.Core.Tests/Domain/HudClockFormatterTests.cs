using CozyHouse.Core.Domain;
using Xunit;

namespace CozyHouse.Core.Tests.Domain;

public sealed class HudClockFormatterTests
{
    [Theory]
    [InlineData(2026, 12, 31, 9, 7, "09:07", "Kam, 31 Des", "Kamis, 31 Desember 2026")]
    [InlineData(2027, 1, 3, 0, 0, "00:00", "Min, 3 Jan", "Minggu, 3 Januari 2027")]
    [InlineData(2026, 8, 12, 23, 59, "23:59", "Rab, 12 Agu", "Rabu, 12 Agustus 2026")]
    public void Format_ReturnsExpectedIndonesianTimeAndDate(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        string expectedTime,
        string expectedShortDate,
        string expectedFullDate)
    {
        var now = new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(7));
        HudClockSnapshot snapshot = HudClockFormatter.Format(now);

        Assert.Equal(expectedTime, snapshot.TimeText);
        Assert.Equal(expectedShortDate, snapshot.ShortDateText);
        Assert.Equal(expectedFullDate, snapshot.FullDateText);
    }

    [Fact]
    public void Format_ProducesDistinctMinuteKeyForConsecutiveMinutes()
    {
        var a = new DateTimeOffset(2026, 12, 31, 9, 7, 10, TimeSpan.FromHours(7));
        var b = new DateTimeOffset(2026, 12, 31, 9, 7, 55, TimeSpan.FromHours(7));
        var c = new DateTimeOffset(2026, 12, 31, 9, 8, 0, TimeSpan.FromHours(7));

        Assert.Equal(HudClockFormatter.Format(a).MinuteKey, HudClockFormatter.Format(b).MinuteKey);
        Assert.NotEqual(HudClockFormatter.Format(b).MinuteKey, HudClockFormatter.Format(c).MinuteKey);
    }

    [Theory]
    [InlineData(-15, "0")]
    [InlineData(0, "0")]
    [InlineData(125, "125")]
    public void FormatCoins_ClampsNegativeValuesAndFormatsPositive(int balance, string expected)
    {
        Assert.Equal(expected, HudClockFormatter.FormatCoins(balance));
    }
}
