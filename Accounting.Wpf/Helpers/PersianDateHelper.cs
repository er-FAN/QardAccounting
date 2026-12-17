using System;
using System.Globalization;

namespace Accounting.Wpf.Helpers;

/// <summary>
/// Converts UTC DateTimes to/from Persian (Solar Hijri / شمسی) dates and provides date-range presets.
/// </summary>
public static class PersianDateHelper
{
    private static readonly PersianCalendar Calendar = new();

    private static readonly string[] PersianMonths =
    {
        "فروردین", "اردیبهشت", "خرداد",
        "تیر", "مرداد", "شهریور",
        "مهر", "آبان", "آذر",
        "دی", "بهمن", "اسفند"
    };

    public static string ToPersianDate(DateTime utcOrLocal, bool includeTime = false)
    {
        var local = utcOrLocal.Kind == DateTimeKind.Utc
            ? utcOrLocal.ToLocalTime()
            : utcOrLocal.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(utcOrLocal, DateTimeKind.Utc).ToLocalTime()
                : utcOrLocal;

        var year = Calendar.GetYear(local);
        var month = Calendar.GetMonth(local);
        var day = Calendar.GetDayOfMonth(local);

        var datePart = $"{year:0000}/{month:00}/{day:00}";
        return includeTime ? $"{datePart} {local:HH:mm}" : datePart;
    }

    public static string ToPersianLongDate(DateTime utcOrLocal)
    {
        var local = utcOrLocal.Kind == DateTimeKind.Utc
            ? utcOrLocal.ToLocalTime()
            : utcOrLocal;

        var year = Calendar.GetYear(local);
        var month = Calendar.GetMonth(local);
        var day = Calendar.GetDayOfMonth(local);
        var monthName = PersianMonths[month - 1];
        return $"{day} {monthName} {year}";
    }

    /// <summary>
    /// Parses either a Persian date (e.g. 1405/09/26 or ۱۴۰۵/۰۹/۲۶) or Gregorian ISO date (2026-12-17)
    /// into a UTC DateTime at local start-of-day (or end-of-day when <paramref name="endOfDay"/> is true).
    /// </summary>
    public static bool TryParseFlexibleDateToUtc(string? input, bool endOfDay, out DateTime utcResult)
    {
        utcResult = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var normalized = NormalizeDigits(input.Trim()).Replace('-', '/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], out var y) ||
            !int.TryParse(parts[1], out var m) ||
            !int.TryParse(parts[2], out var d))
        {
            return false;
        }

        try
        {
            DateTime localDate;
            if (y is >= 1300 and <= 1599)
            {
                localDate = Calendar.ToDateTime(y, m, d, 0, 0, 0, 0);
                localDate = DateTime.SpecifyKind(localDate, DateTimeKind.Local);
            }
            else if (y is >= 1900 and <= 2200)
            {
                localDate = new DateTime(y, m, d, 0, 0, 0, DateTimeKind.Local);
            }
            else
            {
                return false;
            }

            if (endOfDay)
                localDate = localDate.AddDays(1).AddTicks(-1);

            utcResult = localDate.ToUniversalTime();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static (DateTime FromUtc, DateTime ToUtc) GetPresetRangeUtc(string presetKey)
    {
        var nowLocal = DateTime.Now;
        var todayStartLocal = nowLocal.Date;

        return presetKey switch
        {
            "Today" => (
                DateTime.SpecifyKind(todayStartLocal, DateTimeKind.Local).ToUniversalTime(),
                DateTime.SpecifyKind(todayStartLocal.AddDays(1).AddTicks(-1), DateTimeKind.Local).ToUniversalTime()),
            "CurrentWeek" => GetIranianWeekRangeUtc(todayStartLocal),
            "CurrentMonth" => GetPersianMonthRangeUtc(todayStartLocal, 0),
            "PreviousMonth" => GetPersianMonthRangeUtc(todayStartLocal, -1),
            _ => (
                DateTime.SpecifyKind(todayStartLocal.AddDays(-30), DateTimeKind.Local).ToUniversalTime(),
                DateTime.SpecifyKind(todayStartLocal.AddDays(1).AddTicks(-1), DateTimeKind.Local).ToUniversalTime())
        };
    }

    private static (DateTime FromUtc, DateTime ToUtc) GetIranianWeekRangeUtc(DateTime todayLocal)
    {
        // Saturday is DayOfWeek.Saturday (6) — start of Iranian week
        int daysSinceSaturday = ((int)todayLocal.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7;
        var weekStart = todayLocal.AddDays(-daysSinceSaturday);
        var weekEnd = weekStart.AddDays(7).AddTicks(-1);
        return (
            DateTime.SpecifyKind(weekStart, DateTimeKind.Local).ToUniversalTime(),
            DateTime.SpecifyKind(weekEnd, DateTimeKind.Local).ToUniversalTime());
    }

    private static (DateTime FromUtc, DateTime ToUtc) GetPersianMonthRangeUtc(DateTime todayLocal, int monthOffset)
    {
        var shifted = monthOffset == 0 ? todayLocal : Calendar.AddMonths(todayLocal, monthOffset);
        var y = Calendar.GetYear(shifted);
        var m = Calendar.GetMonth(shifted);
        var daysInMonth = Calendar.GetDaysInMonth(y, m);

        var start = DateTime.SpecifyKind(Calendar.ToDateTime(y, m, 1, 0, 0, 0, 0), DateTimeKind.Local);
        var end = DateTime.SpecifyKind(Calendar.ToDateTime(y, m, daysInMonth, 23, 59, 59, 999), DateTimeKind.Local);
        return (start.ToUniversalTime(), end.ToUniversalTime());
    }

    public static string NormalizeDigits(string value)
    {
        var chars = value.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = chars[i] switch
            {
                >= '۰' and <= '۹' => (char)('0' + (chars[i] - '۰')),
                >= '٠' and <= '٩' => (char)('0' + (chars[i] - '٠')),
                _ => chars[i]
            };
        }
        return new string(chars);
    }
}
