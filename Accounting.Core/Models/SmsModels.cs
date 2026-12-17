using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Accounting.Core.Models;

/// <summary>
/// Singleton configuration for Kavenegar SMS panel integration, automated operation notifications,
/// due-date reminders, and editable Persian message templates.
/// </summary>
[Table("SmsSettings")]
public class SmsSettings
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    public bool IsEnabled { get; set; }

    [MaxLength(256)]
    public string? ApiKey { get; set; }

    [MaxLength(30)]
    public string? SenderLineNumber { get; set; }

    // Operation event toggles
    public bool SendOnMemberCreated { get; set; } = true;
    public bool SendOnDeposit { get; set; } = true;
    public bool SendOnWithdrawal { get; set; } = true;
    public bool SendOnLoanDisbursed { get; set; } = true;
    public bool SendOnInstallmentCollected { get; set; } = true;
    public bool SendOnMembershipFeeCreated { get; set; } = true;
    public bool SendOnMembershipFeeCollected { get; set; } = true;
    public bool SendOnRealTransaction { get; set; } = true;

    // Due-date reminder settings
    public bool EnableInstallmentDueReminder { get; set; } = true;
    public int InstallmentReminderDaysBefore { get; set; } = 3;
    public bool SendOnInstallmentDueDay { get; set; } = true;

    public bool EnableMembershipFeeDueReminder { get; set; } = true;
    public int MembershipFeeReminderDaysBefore { get; set; } = 3;
    public bool SendOnMembershipFeeDueDay { get; set; } = true;

    public bool AutoSendDueRemindersOnStartup { get; set; } = true;

    // Persian message templates
    [Required]
    [MaxLength(1000)]
    public string TemplateMemberCreated { get; set; } =
        "{نام} گرامی، عضویت شما در {صندوق} در تاریخ {تاریخ} با موفقیت ثبت شد.";

    [Required]
    [MaxLength(1000)]
    public string TemplateDeposit { get; set; } =
        "{نام} گرامی، مبلغ {مبلغ} ریال در تاریخ {تاریخ} به حساب پس‌انداز شما در {صندوق} واریز شد. موجودی فعلی: {موجودی} ریال.";

    [Required]
    [MaxLength(1000)]
    public string TemplateWithdrawal { get; set; } =
        "{نام} گرامی، مبلغ {مبلغ} ریال در تاریخ {تاریخ} از حساب پس‌انداز شما در {صندوق} برداشت شد. موجودی فعلی: {موجودی} ریال.";

    [Required]
    [MaxLength(1000)]
    public string TemplateLoanDisbursed { get; set; } =
        "{نام} گرامی، تسهیلات «{عنوان}» به مبلغ {مبلغ} ریال در تاریخ {تاریخ} در {صندوق} پرداخت شد. سررسید اولین قسط: {سررسید}.";

    [Required]
    [MaxLength(1000)]
    public string TemplateInstallmentCollected { get; set; } =
        "{نام} گرامی، قسط «{عنوان}» به مبلغ {مبلغ} ریال در تاریخ {تاریخ} در {صندوق} ثبت شد. مانده باقیمانده: {موجودی} ریال.";

    [Required]
    [MaxLength(1000)]
    public string TemplateMembershipFeeCreated { get; set; } =
        "{نام} گرامی، حق عضویت «{عنوان}» به مبلغ {مبلغ} ریال تا سررسید {سررسید} در {صندوق} برای شما ثبت شد.";

    [Required]
    [MaxLength(1000)]
    public string TemplateMembershipFeeCollected { get; set; } =
        "{نام} گرامی، پرداخت حق عضویت «{عنوان}» به مبلغ {مبلغ} ریال در تاریخ {تاریخ} در {صندوق} ثبت شد.";

    [Required]
    [MaxLength(1000)]
    public string TemplateRealTransaction { get; set; } =
        "{نام} گرامی، تراکنش «{توضیحات}» به مبلغ {مبلغ} ریال در تاریخ {تاریخ} در {صندوق} ثبت شد.";

    [Required]
    [MaxLength(1000)]
    public string TemplateInstallmentDueReminder { get; set; } =
        "{نام} گرامی، یادآور سررسید قسط «{عنوان}» به مبلغ {مبلغ} ریال ({وضعیت_سررسید}) در تاریخ {سررسید}. {صندوق}";

    [Required]
    [MaxLength(1000)]
    public string TemplateMembershipFeeDueReminder { get; set; } =
        "{نام} گرامی، یادآور پرداخت حق عضویت «{عنوان}» به مبلغ {مبلغ} ریال ({وضعیت_سررسید}) تا تاریخ {سررسید}. {صندوق}";

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Persisted history of every SMS attempt and Kavenegar delivery status update.
/// </summary>
[Table("SmsLogs")]
public class SmsLog
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? RecipientPartyId { get; set; }

    [ForeignKey(nameof(RecipientPartyId))]
    public AccountParty? RecipientParty { get; set; }

    [Required]
    [MaxLength(200)]
    public string RecipientName { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    public string PhoneNumber { get; set; } = string.Empty;

    [Required]
    [MaxLength(2000)]
    public string MessageText { get; set; } = string.Empty;

    public SmsEventType EventType { get; set; } = SmsEventType.Manual;

    public SmsDeliveryStatus Status { get; set; } = SmsDeliveryStatus.Pending;

    public long? KavenegarMessageId { get; set; }

    public int? KavenegarStatusCode { get; set; }

    [MaxLength(250)]
    public string? KavenegarStatusText { get; set; }

    [MaxLength(30)]
    public string? SenderLineNumber { get; set; }

    [Column(TypeName = "TEXT")]
    public decimal? Cost { get; set; }

    public Guid? RelatedTransactionId { get; set; }

    public Guid? RelatedScheduledTaskId { get; set; }

    /// <summary>
    /// Offset in days relative to due date (0 = on due day, 3 = 3 days before due date)
    /// used to prevent duplicate due reminders for the same ScheduledTask.
    /// </summary>
    public int? ReminderOffsetDays { get; set; }

    [MaxLength(1000)]
    public string? ErrorMessage { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? SentAtUtc { get; set; }

    public DateTime? LastStatusCheckedAtUtc { get; set; }
}
