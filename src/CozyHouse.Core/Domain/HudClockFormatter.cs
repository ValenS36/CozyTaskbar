using System.Globalization;

namespace CozyHouse.Core.Domain;

/// <summary>
/// Broad local time-of-day bucket driving the icon displayed beside the overlay clock.
/// </summary>
public enum HudTimeOfDayPhase
{
    Morning, // 05:00-10:59
    Day,     // 11:00-14:59
    Evening, // 15:00-17:59
    Night    // 18:00-04:59
}

/// <summary>
/// Locale-independent Indonesian clock and date snapshot rendered in the overlay bottom bar.
/// </summary>
public sealed record HudClockSnapshot(
    string TimeText,
    string ShortDateText,
    string FullDateText,
    long MinuteKey,
    HudTimeOfDayPhase Phase,
    string PhaseLabel);

/// <summary>
/// Formats local time, Indonesian dates, time-of-day phase, and coin balances for the taskbar house HUD.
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

    public static HudTimeOfDayPhase GetPhase(int hour) => hour switch
    {
        >= 5 and <= 10 => HudTimeOfDayPhase.Morning,
        >= 11 and <= 14 => HudTimeOfDayPhase.Day,
        >= 15 and <= 17 => HudTimeOfDayPhase.Evening,
        _ => HudTimeOfDayPhase.Night
    };

    public static string GetPhaseLabel(HudTimeOfDayPhase phase) => phase switch
    {
        HudTimeOfDayPhase.Morning => "Pagi",
        HudTimeOfDayPhase.Day => "Siang",
        HudTimeOfDayPhase.Evening => "Sore",
        _ => "Malam"
    };

    public static HudClockSnapshot Format(DateTimeOffset localNow)
    {
        int dayIndex = (int)localNow.DayOfWeek;
        int monthIndex = localNow.Month - 1;
        string timeText = localNow.ToString("HH:mm", CultureInfo.InvariantCulture);
        string shortDateText = $"{ShortDays[dayIndex]}, {localNow.Day} {ShortMonths[monthIndex]}";
        string fullDateText = $"{FullDays[dayIndex]}, {localNow.Day} {FullMonths[monthIndex]} {localNow.Year}";
        long minuteKey = (((long)localNow.Year * 10000L) + (localNow.Month * 100L) + localNow.Day) * 1440L
                         + (localNow.Hour * 60L) + localNow.Minute;
        HudTimeOfDayPhase phase = GetPhase(localNow.Hour);
        string phaseLabel = GetPhaseLabel(phase);

        return new HudClockSnapshot(timeText, shortDateText, fullDateText, minuteKey, phase, phaseLabel);
    }

    public static string FormatCoins(int balance) =>
        Math.Max(0, balance).ToString(CultureInfo.InvariantCulture);
}
