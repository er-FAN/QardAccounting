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
            TaskExecutionStatus.Completed => "#D1FAE5",
            TaskExecutionStatus.InProgress => "#DBEAFE",
            TaskExecutionStatus.Pending => "#FEF3C7",
            TaskExecutionStatus.Overdue => "#FEE4E2",
            TaskExecutionStatus.Cancelled => "#E8EEEC",
            TransactionStatus.Posted => "#D1FAE5",
            TransactionStatus.Reversed => "#FEE4E2",
            SmsDeliveryStatus.Delivered => "#D1FAE5",
            SmsDeliveryStatus.SentToOperator => "#DBEAFE",
            SmsDeliveryStatus.Queued or SmsDeliveryStatus.Pending => "#FEF3C7",
            SmsDeliveryStatus.Failed or SmsDeliveryStatus.Undelivered => "#FEE4E2",
            SmsDeliveryStatus.Skipped or SmsDeliveryStatus.Cancelled => "#E8EEEC",
            bool b => b ? "#D1FAE5" : "#E8EEEC",
            _ => "#E8EEEC"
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
            TaskExecutionStatus.Completed => "#046C4E",
            TaskExecutionStatus.InProgress => "#1D4ED8",
            TaskExecutionStatus.Pending => "#9A5B00",
            TaskExecutionStatus.Overdue => "#B42318",
            TaskExecutionStatus.Cancelled => "#626D6A",
            TransactionStatus.Posted => "#046C4E",
            TransactionStatus.Reversed => "#B42318",
            SmsDeliveryStatus.Delivered => "#046C4E",
            SmsDeliveryStatus.SentToOperator => "#1D4ED8",
            SmsDeliveryStatus.Queued or SmsDeliveryStatus.Pending => "#9A5B00",
            SmsDeliveryStatus.Failed or SmsDeliveryStatus.Undelivered => "#B42318",
            SmsDeliveryStatus.Skipped or SmsDeliveryStatus.Cancelled => "#626D6A",
            bool b => b ? "#046C4E" : "#626D6A",
            _ => "#3F4947"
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

        SmsDeliveryStatus.Pending => "در انتظار",
        SmsDeliveryStatus.Queued => "در صف کاوه‌نگار",
        SmsDeliveryStatus.SentToOperator => "ارسال به مخابرات",
        SmsDeliveryStatus.Delivered => "تحویل‌شده به گیرنده",
        SmsDeliveryStatus.Undelivered => "تحویل‌نشده",
        SmsDeliveryStatus.Failed => "ناموفق / خطا",
        SmsDeliveryStatus.Skipped => "ردشده (بدون شماره)",
        SmsDeliveryStatus.Cancelled => "لغوشده",

        SmsEventType.Manual => "ارسال دستی / گروهی",
        SmsEventType.MemberCreated => "ثبت عضو جدید",
        SmsEventType.Deposit => "واریز به سپرده",
        SmsEventType.Withdrawal => "برداشت از سپرده",
        SmsEventType.LoanDisbursed => "پرداخت تسهیلات",
        SmsEventType.InstallmentCollected => "وصول قسط وام",
        SmsEventType.MembershipFeeCreated => "تعریف حق عضویت",
        SmsEventType.MembershipFeeCollected => "وصول حق عضویت",
        SmsEventType.RealTransaction => "سند / تراکنش واقعی",
        SmsEventType.InstallmentDueBeforeReminder => "یادآور پیش از سررسید قسط",
        SmsEventType.InstallmentDueDayReminder => "یادآور روز سررسید قسط",
        SmsEventType.MembershipFeeDueBeforeReminder => "یادآور پیش از سررسید حق عضویت",
        SmsEventType.MembershipFeeDueDayReminder => "یادآور روز سررسید حق عضویت",

        _ => value?.ToString() ?? string.Empty
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
