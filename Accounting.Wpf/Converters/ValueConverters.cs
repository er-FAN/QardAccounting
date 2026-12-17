using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Accounting.Core.Models;
using Accounting.Wpf.Helpers;

namespace Accounting.Wpf.Converters;

public sealed class RialAmountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var withUnit = string.Equals(parameter?.ToString(), "unit", StringComparison.OrdinalIgnoreCase);
        var hideZero = string.Equals(parameter?.ToString(), "hidezero", StringComparison.OrdinalIgnoreCase);

        if (value is decimal dec)
        {
            if (hideZero && dec == 0m) return "—";
            return CurrencyFormatHelper.FormatRial(dec, withUnit);
        }

        if (value is double dbl)
            return CurrencyFormatHelper.FormatRial((decimal)dbl, withUnit);

        if (value is int i)
            return CurrencyFormatHelper.FormatRial(i, withUnit);

        return "0";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return CurrencyFormatHelper.TryParseAmount(value?.ToString(), out var dec) ? dec : 0m;
    }
}

public sealed class PersianDateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var includeTime = string.Equals(parameter?.ToString(), "time", StringComparison.OrdinalIgnoreCase);

        if (value is DateTime dt)
            return PersianDateHelper.ToPersianDate(dt, includeTime);

        return "—";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var invert = string.Equals(parameter?.ToString(), "invert", StringComparison.OrdinalIgnoreCase);
        var flag = value is bool b && b;
        if (invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility v && v == Visibility.Visible;
}

public sealed class ZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var invert = string.Equals(parameter?.ToString(), "invert", StringComparison.OrdinalIgnoreCase);
        var isZero = value switch
        {
            int i => i == 0,
            decimal d => d == 0m,
            _ => value is null
        };
        if (invert) isZero = !isZero;
        return isZero ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var invert = string.Equals(parameter?.ToString(), "invert", StringComparison.OrdinalIgnoreCase);
        var hasValue = value is not null && (value is not string s || !string.IsNullOrWhiteSpace(s));
        if (invert) hasValue = !hasValue;
        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class StatusToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hex = value switch
        {
            TaskExecutionStatus.Completed => "#ECFDF5",
            TaskExecutionStatus.InProgress => "#EFF6FF",
            TaskExecutionStatus.Pending => "#FFFBEB",
            TaskExecutionStatus.Overdue => "#FEF2F2",
            TaskExecutionStatus.Cancelled => "#F1F5F9",
            TransactionStatus.Posted => "#ECFDF5",
            TransactionStatus.Reversed => "#FEF2F2",
            bool b => b ? "#ECFDF5" : "#F1F5F9",
            _ => "#F1F5F9"
        };
        return (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class StatusToForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hex = value switch
        {
            TaskExecutionStatus.Completed => "#047857",
            TaskExecutionStatus.InProgress => "#1D4ED8",
            TaskExecutionStatus.Pending => "#B45309",
            TaskExecutionStatus.Overdue => "#B91C1C",
            TaskExecutionStatus.Cancelled => "#64748B",
            TransactionStatus.Posted => "#047857",
            TransactionStatus.Reversed => "#B91C1C",
            bool b => b ? "#047857" : "#64748B",
            _ => "#475569"
        };
        return (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class ActiveBoolTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b && b ? "فعال" : "غیرفعال";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolInvertConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b ? !b : false;
}

public sealed class EnumPersianConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        TransactionDirection.Inbound => "واریز به صندوق (ورودی)",
        TransactionDirection.Outbound => "پرداخت / برداشت (خروجی)",
        TransactionDirection.InternalRealTransfer => "انتقال بین حساب‌های واقعی صندوق",

        PaymentMethodDisplay.Cash => "نقدی",
        PaymentMethodDisplay.CardToCard => "کارت‌به‌کارت",
        PaymentMethodDisplay.BankTransfer => "انتقال بانکی / حواله",
        PaymentMethodDisplay.PayaOrSatna => "پایا / ساتنا",
        PaymentMethodDisplay.Check => "چک",
        PaymentMethodDisplay.OnlineGateway => "درگاه اینترنتی",
        PaymentMethodDisplay.Other => "سایر",

        VirtualAccountType.UnallocatedHolding => "مبالغ تخصیص‌نیافته (سیستمی)",
        VirtualAccountType.MemberPersonalBalance => "پس‌انداز / سپرده عضو",
        VirtualAccountType.FundGeneralPool => "حساب عمومی صندوق (سیستمی)",
        VirtualAccountType.MembershipFees => "حق عضویت (سیستمی)",
        VirtualAccountType.LoanInstallments => "اقساط وام (سیستمی)",
        VirtualAccountType.OverpaymentRefundHolding => "اضافه‌پرداختی قابل بازگشت (سیستمی)",
        VirtualAccountType.PrepaymentCredit => "اعتبار پیش‌پرداخت طرف حساب",
        VirtualAccountType.Other => "سرفصل اختصاصی / سایر",

        ScheduledTaskType.LoanParent => "پرونده وام",
        ScheduledTaskType.LoanInstallment => "قسط وام",
        ScheduledTaskType.MembershipFee => "حق عضویت",
        ScheduledTaskType.OverpaymentRefund => "بازگشت اضافه‌پرداخت",
        ScheduledTaskType.GeneralTask => "وظیفه عمومی",

        TaskCreationSource.UpfrontBatch => "تولید دسته‌ای اولیه",
        TaskCreationSource.AutoScheduled => "زمان‌بندی خودکار",
        TaskCreationSource.ManualByAdmin => "ثبت دستی مدیر",
        TaskCreationSource.AutoOverpaymentRule => "قانون خودکار اضافه‌پرداخت",

        TaskExecutionStatus.Pending => "در انتظار",
        TaskExecutionStatus.InProgress => "در جریان",
        TaskExecutionStatus.Completed => "تسویه‌شده",
        TaskExecutionStatus.Overdue => "معوق",
        TaskExecutionStatus.Cancelled => "لغوشده",

        VirtualTransactionType.InboundToUnallocated => "ورود به حساب معلق",
        VirtualTransactionType.AllocationFromUnallocated => "تخصیص از حساب معلق",
        VirtualTransactionType.VirtualTransfer => "انتقال دفتری / معین",
        VirtualTransactionType.OutboundFromVirtual => "خروج از حساب مجازی",
        VirtualTransactionType.Reversal => "سند برگشتی",

        TransactionStatus.Posted => "ثبت‌شده",
        TransactionStatus.Reversed => "برگشت‌خورده",

        PartyType.Individual => "حقیقی",
        PartyType.Organization => "حقوقی",

        MembershipFeeType.Monthly => "ماهانه",
        MembershipFeeType.Annual => "سالانه",
        MembershipFeeType.Registration => "ثبت‌نام / ورود",
        MembershipFeeType.SpecialContribution => "مشارکت ویژه",

        _ => value?.ToString() ?? string.Empty
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
