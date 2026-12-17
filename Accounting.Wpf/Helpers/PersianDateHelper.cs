using System;
using System.Collections.Generic;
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

    public static IReadOnlyList<string> MonthNames => PersianMonths;

    public static string GetMonthName(int month) =>
        month is >= 1 and <= 12 ? PersianMonths[month - 1] : string.Empty;

    public static (int Year, int Month, int Day) GetPersianYmd(DateTime utcOrLocal)
    {
        if (utcOrLocal.Year < 623)
            return (1400, 1, 1);

        var local = utcOrLocal.Kind == DateTimeKind.Utc
            ? utcOrLocal.ToLocalTime()
            : utcOrLocal.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(utcOrLocal, DateTimeKind.Utc).ToLocalTime()
                : utcOrLocal;

        if (local < Calendar.MinSupportedDateTime || local > Calendar.MaxSupportedDateTime)
            return (1400, 1, 1);

        return (Calendar.GetYear(local), Calendar.GetMonth(local), Calendar.GetDayOfMonth(local));
    }

    public static int GetDaysInPersianMonth(int year, int month)
    {
        if (year < 1 || year > 9378 || month < 1 || month > 12) return 30;
        return Calendar.GetDaysInMonth(year, month);
    }

    /// <summary>
    /// Returns 0 for Saturday, 1 for Sunday, ..., 6 for Friday.
    /// </summary>
    public static int GetFirstDayOfMonthOffset(int year, int month)
    {
        var dt = Calendar.ToDateTime(year, month, 1, 0, 0, 0, 0);
        return ((int)dt.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7;
    }

    public static string FormatPersianDate(int year, int month, int day, bool includeTime = false, int hour = 0, int minute = 0)
    {
        var datePart = $"{year:0000}/{month:00}/{day:00}";
        return includeTime ? $"{datePart} {hour:00}:{minute:00}" : datePart;
    }

    public static bool TryParsePersianParts(
        string? input,
        out int year,
        out int month,
        out int day,
        out int hour,
        out int minute)
    {
        year = month = day = hour = minute = 0;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var normalized = NormalizeDigits(input.Trim()).Replace('-', '/');
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens.Length > 2)
            return false;

        var dateParts = tokens[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (dateParts.Length != 3 ||
            !int.TryParse(dateParts[0], out year) ||
            !int.TryParse(dateParts[1], out month) ||
            !int.TryParse(dateParts[2], out day))
        {
            return false;
        }

        if (tokens.Length == 2)
        {
            var timeParts = tokens[1].Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (timeParts.Length < 2 ||
                !int.TryParse(timeParts[0], out hour) ||
                !int.TryParse(timeParts[1], out minute) ||
                hour < 0 || hour > 23 || minute < 0 || minute > 59)
            {
                return false;
            }
        }

        try
        {
            if (year is >= 1300 and <= 1599)
            {
                _ = Calendar.ToDateTime(year, month, day, hour, minute, 0, 0);
                return true;
            }

            if (year is >= 1900 and <= 2200)
            {
                var greg = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local);
                year = Calendar.GetYear(greg);
                month = Calendar.GetMonth(greg);
                day = Calendar.GetDayOfMonth(greg);
                return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    public static string ToPersianDate(DateTime utcOrLocal, bool includeTime = false)
    {
        if (utcOrLocal.Year < 623)
            return "—";

        var local = utcOrLocal.Kind == DateTimeKind.Utc
            ? utcOrLocal.ToLocalTime()
            : utcOrLocal.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(utcOrLocal, DateTimeKind.Utc).ToLocalTime()
                : utcOrLocal;

        if (local < Calendar.MinSupportedDateTime || local > Calendar.MaxSupportedDateTime)
            return "—";

        var year = Calendar.GetYear(local);
        var month = Calendar.GetMonth(local);
        var day = Calendar.GetDayOfMonth(local);

        var datePart = $"{year:0000}/{month:00}/{day:00}";
        return includeTime ? $"{datePart} {local:HH:mm}" : datePart;
    }

    public static string ToPersianLongDate(DateTime utcOrLocal)
    {
        if (utcOrLocal.Year < 623)
            return "—";

        var local = utcOrLocal.Kind == DateTimeKind.Utc
            ? utcOrLocal.ToLocalTime()
            : utcOrLocal;

        if (local < Calendar.MinSupportedDateTime || local > Calendar.MaxSupportedDateTime)
            return "—";

        var year = Calendar.GetYear(local);
        var month = Calendar.GetMonth(local);
        var day = Calendar.GetDayOfMonth(local);
        var monthName = PersianMonths[month - 1];
        return $"{day} {monthName} {year}";
    }

    /// <summary>
    /// Parses either a Persian date (e.g. 1405/09/26 or 1405/09/26 14:30) or Gregorian ISO date (2026-12-17)
    /// into a UTC DateTime at local start-of-day (or end-of-day when <paramref name="endOfDay"/> is true and no time is given).
    /// </summary>
    public static bool TryParseFlexibleDateToUtc(string? input, bool endOfDay, out DateTime utcResult)
    {
        utcResult = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var normalized = NormalizeDigits(input.Trim()).Replace('-', '/');
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens.Length > 2)
            return false;

        var parts = tokens[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], out var y) ||
            !int.TryParse(parts[1], out var m) ||
            !int.TryParse(parts[2], out var d))
        {
            return false;
        }

        int hour = 0, minute = 0, second = 0;
        var hasTime = false;
        if (tokens.Length == 2)
        {
            var tParts = tokens[1].Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (tParts.Length < 2 ||
                !int.TryParse(tParts[0], out hour) ||
                !int.TryParse(tParts[1], out minute) ||
                hour < 0 || hour > 23 || minute < 0 || minute > 59)
            {
                return false;
            }
            if (tParts.Length >= 3 && int.TryParse(tParts[2], out var sec) && sec >= 0 && sec <= 59)
                second = sec;
            hasTime = true;
        }

        try
        {
            DateTime localDate;
            if (y is >= 1300 and <= 1599)
            {
                localDate = Calendar.ToDateTime(y, m, d, hour, minute, second, 0);
                localDate = DateTime.SpecifyKind(localDate, DateTimeKind.Local);
            }
            else if (y is >= 1900 and <= 2200)
            {
                localDate = new DateTime(y, m, d, hour, minute, second, DateTimeKind.Local);
            }
            else
            {
                return false;
            }

            if (!hasTime && endOfDay)
                localDate = localDate.AddDays(1).AddTicks(-1);

            utcResult = localDate.ToUniversalTime();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseFlexibleDateTimeToUtc(string? input, out bool hasExplicitTime, out DateTime utcResult)
    {
        hasExplicitTime = false;
        utcResult = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var normalized = NormalizeDigits(input.Trim()).Replace('-', '/');
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        hasExplicitTime = tokens.Length == 2;
        return TryParseFlexibleDateToUtc(input, endOfDay: false, out utcResult);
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
