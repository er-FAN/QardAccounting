using System;
using System.Globalization;

namespace Accounting.Wpf.Helpers;

public static class CurrencyFormatHelper
{
    private static readonly NumberFormatInfo TabularRialFormat = new()
    {
        NumberGroupSeparator = ",",
        NumberGroupSizes = new[] { 3 },
        NumberDecimalDigits = 0,
        NegativeSign = "-"
    };

    public static string FormatRial(decimal amount, bool withUnit = false)
    {
        var formatted = amount < 0m
            ? $"\u200E{amount.ToString("N0", TabularRialFormat)}\u200E"
            : amount.ToString("N0", TabularRialFormat);
        return withUnit ? $"{formatted} ریال" : formatted;
    }

    public static string FormatSignedRial(decimal amount, bool withUnit = false)
    {
        if (amount == 0m) return withUnit ? "0 ریال" : "0";
        var prefix = amount > 0m ? "+" : "-";
        var abs = Math.Abs(amount).ToString("N0", TabularRialFormat);
        var core = $"\u200E{prefix}{abs}\u200E";
        return withUnit ? $"{core} ریال" : core;
    }

    public static bool TryParseAmount(string? input, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var normalized = PersianDateHelper.NormalizeDigits(input)
            .Replace(",", string.Empty)
            .Replace("٬", string.Empty)
            .Replace("ریال", string.Empty)
            .Replace("تومان", string.Empty)
            .Trim();

        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
    }
}
