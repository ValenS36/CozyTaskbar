using System.Globalization;

namespace CozyHouse.Core.Domain;

/// <summary>
/// Locale-independent Indonesian clock and date snapshot rendered in the overlay bottom bar.
/// </summary>
public sealed record HudClockSnapshot(
    string TimeText,
    string ShortDateText,
    string FullDateText,
    long MinuteKey);

/// <summary>
/// Formats local time, Indonesian dates, and coin balances for the taskbar house HUD.
/// </summary>
public static class HudClockFormatter
{
    private static readonly string[] ShortDays =
        ["Min", "Sen", "Sel", "Rab", "Kam", "Jum", "Sab"];

    private static readonly string[] FullDays =
        ["Minggu", "Senin", "Selasa", "Rabu", "Kamis", "Jumat", "Sabtu"];

    private static readonly string[] ShortMonths =
        ["Jan", "Feb", "Mar", "Apr", "Mei", "Jun", "Jul", "Agu", "Sep", "Okt", "Nov", "Des"];

    private static readonly string[] FullMonths =
        ["Januari", "Februari", "Maret", "April", "Mei", "Juni", "Juli", "Agustus", "September", "Oktober", "November", "Desember"];

    public static HudClockSnapshot Format(DateTimeOffset localNow)
    {
        int dayIndex = (int)localNow.DayOfWeek;
        int monthIndex = localNow.Month - 1;
        string timeText = localNow.ToString("HH:mm", CultureInfo.InvariantCulture);
        string shortDateText = $"{ShortDays[dayIndex]}, {localNow.Day} {ShortMonths[monthIndex]}";
        string fullDateText = $"{FullDays[dayIndex]}, {localNow.Day} {FullMonths[monthIndex]} {localNow.Year}";
        long minuteKey = (((long)localNow.Year * 10000L) + (localNow.Month * 100L) + localNow.Day) * 1440L
                         + (localNow.Hour * 60L) + localNow.Minute;

        return new HudClockSnapshot(timeText, shortDateText, fullDateText, minuteKey);
    }

    public static string FormatCoins(int balance) =>
        Math.Max(0, balance).ToString(CultureInfo.InvariantCulture);
}
