using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Accounting.Core.Data;
using Accounting.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accounting.Core.Services;

public sealed record SmsEventNotificationRequest
{
    public required SmsEventType EventType { get; init; }
    public required Guid RecipientPartyId { get; init; }
    public string FundName { get; init; } = "صندوق قرض‌الحسنه";
    public decimal? Amount { get; init; }
    public decimal? Balance { get; init; }
    public string? Title { get; init; }
    public DateTime? EventDateUtc { get; init; }
    public DateTime? DueDateUtc { get; init; }
    public string? TrackingCode { get; init; }
    public string? Description { get; init; }
    public Guid? RelatedTransactionId { get; init; }
    public Guid? RelatedScheduledTaskId { get; init; }
}

public sealed record SmsDispatchResult(
    bool Succeeded,
    bool Skipped,
    string Message,
    SmsLog? Log = null);

public sealed record KavenegarAccountInfoResult(
    bool Succeeded,
    string Message,
    decimal RemainCredit,
    DateTime? ExpireDateUtc,
    string? AccountType);

public sealed record SmsReminderBatchResult(
    int CheckedTasksCount,
    int SentCount,
    int SkippedCount,
    int FailedCount,
    string SummaryMessage);

public sealed record SmsLogQueryResult(
    IReadOnlyList<SmsLog> Items,
    int TotalCount,
    int DeliveredOrSentCount,
    int QueuedCount,
    int FailedOrSkippedCount);

public sealed record SmsTemplateTokenInfo(
    string Tag,
    string Label,
    string Description);

public interface ISmsService
{
    Task<SmsSettings> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task<SmsSettings> SaveSettingsAsync(SmsSettings settings, CancellationToken cancellationToken = default);
    Task<SmsSettings> SaveConnectionSettingsAsync(
        bool isEnabled,
        string? apiKey,
        string? senderLineNumber,
        CancellationToken cancellationToken = default);

    Task<KavenegarAccountInfoResult> TestAccountInfoAsync(
        string? overrideApiKey = null,
        CancellationToken cancellationToken = default);

    Task<SmsDispatchResult> SendEventNotificationAsync(
        SmsEventNotificationRequest request,
        CancellationToken cancellationToken = default);

    Task<SmsDispatchResult> SendManualSmsAsync(
        Guid? recipientPartyId,
        string recipientName,
        string phoneNumber,
        string messageText,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SmsDispatchResult>> SendBulkManualSmsAsync(
        IEnumerable<(Guid PartyId, string RecipientName, string PhoneNumber)> recipients,
        string messageTemplate,
        string fundName,
        CancellationToken cancellationToken = default);

    Task<SmsReminderBatchResult> ProcessDueRemindersAsync(
        string fundName,
        bool onlyWhenStartupAutoEnabled = false,
        CancellationToken cancellationToken = default);

    Task<int> RefreshPendingStatusesAsync(
        IEnumerable<Guid>? logIds = null,
        CancellationToken cancellationToken = default);

    Task<SmsDispatchResult> ResendLogAsync(Guid logId, CancellationToken cancellationToken = default);

    Task<SmsLogQueryResult> QueryLogsAsync(
        string? quickSearch = null,
        SmsDeliveryStatus? statusFilter = null,
        SmsEventType? eventTypeFilter = null,
        int pageNumber = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default);
}

public sealed class KavenegarSmsService : ISmsService
{
    private const string KavenegarBaseUrl = "https://api.kavenegar.com/v1";

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    private static readonly PersianCalendar PersianCalendar = new();

    private static readonly VirtualTransactionType[] TaskSettlingTypes =
    {
        VirtualTransactionType.AllocationFromUnallocated,
        VirtualTransactionType.VirtualTransfer,
        VirtualTransactionType.OutboundFromVirtual
    };

    private readonly IServiceScopeFactory _scopeFactory;

    public static readonly IReadOnlyList<SmsTemplateTokenInfo> AvailableTemplateTokens =
    [
        new("{نام}", "نام عضو", "نام و نام خانوادگی یا نام حقوقی عضو"),
        new("{صندوق}", "نام صندوق", "عنوان صندوق قرض‌الحسنه"),
        new("{تاریخ}", "تاریخ", "تاریخ انجام عملیات به شمسی"),
        new("{موجودی}", "موجودی", "موجودی حساب پس‌انداز یا مانده باقیمانده (ریال)"),
        new("{مبلغ}", "مبلغ", "مبلغ تراکنش، وام، قسط یا حق عضویت (ریال)"),
        new("{عنوان}", "عنوان", "عنوان تسهیلات، قسط یا حق عضویت"),
        new("{سررسید}", "تاریخ سررسید", "تاریخ سررسید قسط یا حق عضویت به شمسی"),
        new("{وضعیت_سررسید}", "وضعیت سررسید", "متن وضعیت مانند «۳ روز مانده تا سررسید» یا «امروز سررسید است»"),
        new("{روز_مانده}", "روز مانده", "تعداد روز باقیمانده تا سررسید"),
        new("{شماره_پیگیری}", "شماره پیگیری", "کد پیگیری بانکی یا سند"),
        new("{توضیحات}", "توضیحات", "شرح عملیات ثبت‌شده")
    ];

    public KavenegarSmsService(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<SmsSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var existing = await db.SmsSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is not null)
            return existing;

        var created = new SmsSettings();
        db.SmsSettings.Add(created);
        await db.SaveChangesAsync(cancellationToken);
        return created;
    }

    public async Task<SmsSettings> SaveConnectionSettingsAsync(
        bool isEnabled,
        string? apiKey,
        string? senderLineNumber,
        CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var existing = await db.SmsSettings.FirstOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            existing = new SmsSettings();
            db.SmsSettings.Add(existing);
        }

        existing.IsEnabled = isEnabled;
        existing.ApiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        existing.SenderLineNumber = string.IsNullOrWhiteSpace(senderLineNumber) ? null : NormalizeDigits(senderLineNumber.Trim());
        existing.UpdatedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<SmsSettings> SaveSettingsAsync(SmsSettings settings, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var existing = await db.SmsSettings.FirstOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            existing = new SmsSettings();
            db.SmsSettings.Add(existing);
        }

        existing.IsEnabled = settings.IsEnabled;
        existing.ApiKey = string.IsNullOrWhiteSpace(settings.ApiKey) ? null : settings.ApiKey.Trim();
        existing.SenderLineNumber = string.IsNullOrWhiteSpace(settings.SenderLineNumber) ? null : NormalizeDigits(settings.SenderLineNumber.Trim());

        existing.SendOnMemberCreated = settings.SendOnMemberCreated;
        existing.SendOnDeposit = settings.SendOnDeposit;
        existing.SendOnWithdrawal = settings.SendOnWithdrawal;
        existing.SendOnLoanDisbursed = settings.SendOnLoanDisbursed;
        existing.SendOnInstallmentCollected = settings.SendOnInstallmentCollected;
        existing.SendOnMembershipFeeCreated = settings.SendOnMembershipFeeCreated;
        existing.SendOnMembershipFeeCollected = settings.SendOnMembershipFeeCollected;
        existing.SendOnRealTransaction = settings.SendOnRealTransaction;

        existing.EnableInstallmentDueReminder = settings.EnableInstallmentDueReminder;
        existing.InstallmentReminderDaysBefore = Math.Clamp(settings.InstallmentReminderDaysBefore, 0, 60);
        existing.SendOnInstallmentDueDay = settings.SendOnInstallmentDueDay;

        existing.EnableMembershipFeeDueReminder = settings.EnableMembershipFeeDueReminder;
        existing.MembershipFeeReminderDaysBefore = Math.Clamp(settings.MembershipFeeReminderDaysBefore, 0, 60);
        existing.SendOnMembershipFeeDueDay = settings.SendOnMembershipFeeDueDay;
        existing.AutoSendDueRemindersOnStartup = settings.AutoSendDueRemindersOnStartup;

        existing.TemplateMemberCreated = FallbackTemplate(settings.TemplateMemberCreated, new SmsSettings().TemplateMemberCreated);
        existing.TemplateDeposit = FallbackTemplate(settings.TemplateDeposit, new SmsSettings().TemplateDeposit);
        existing.TemplateWithdrawal = FallbackTemplate(settings.TemplateWithdrawal, new SmsSettings().TemplateWithdrawal);
        existing.TemplateLoanDisbursed = FallbackTemplate(settings.TemplateLoanDisbursed, new SmsSettings().TemplateLoanDisbursed);
        existing.TemplateInstallmentCollected = FallbackTemplate(settings.TemplateInstallmentCollected, new SmsSettings().TemplateInstallmentCollected);
        existing.TemplateMembershipFeeCreated = FallbackTemplate(settings.TemplateMembershipFeeCreated, new SmsSettings().TemplateMembershipFeeCreated);
        existing.TemplateMembershipFeeCollected = FallbackTemplate(settings.TemplateMembershipFeeCollected, new SmsSettings().TemplateMembershipFeeCollected);
        existing.TemplateRealTransaction = FallbackTemplate(settings.TemplateRealTransaction, new SmsSettings().TemplateRealTransaction);
        existing.TemplateInstallmentDueReminder = FallbackTemplate(settings.TemplateInstallmentDueReminder, new SmsSettings().TemplateInstallmentDueReminder);
        existing.TemplateMembershipFeeDueReminder = FallbackTemplate(settings.TemplateMembershipFeeDueReminder, new SmsSettings().TemplateMembershipFeeDueReminder);
        existing.UpdatedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<KavenegarAccountInfoResult> TestAccountInfoAsync(
        string? overrideApiKey = null,
        CancellationToken cancellationToken = default)
    {
        var apiKey = overrideApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var settings = await GetSettingsAsync(cancellationToken);
            apiKey = settings.ApiKey?.Trim();
        }

        if (string.IsNullOrWhiteSpace(apiKey))
            return new KavenegarAccountInfoResult(false, "کلید API کاوه‌نگار وارد نشده است.", 0m, null, null);

        try
        {
            var url = $"{KavenegarBaseUrl}/{Uri.EscapeDataString(apiKey)}/account/info.json";
            using var response = await SharedHttpClient.GetAsync(url, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var (retStatus, retMessage) = ReadReturnHeader(root);
            if (!response.IsSuccessStatusCode || retStatus != 200)
            {
                return new KavenegarAccountInfoResult(
                    false,
                    $"خطای کاوه‌نگار ({retStatus}): {retMessage}",
                    0m,
                    null,
                    null);
            }

            decimal remainCredit = 0m;
            DateTime? expireDateUtc = null;
            string? accountType = null;

            if (root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Object)
            {
                if (entries.TryGetProperty("remaincredit", out var creditEl))
                    remainCredit = ReadDecimal(creditEl) ?? 0m;

                if (entries.TryGetProperty("expiredate", out var expEl) && expEl.TryGetInt64(out var unixSec) && unixSec > 0)
                    expireDateUtc = DateTimeOffset.FromUnixTimeSeconds(unixSec).UtcDateTime;

                if (entries.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String)
                    accountType = typeEl.GetString();
            }

            return new KavenegarAccountInfoResult(
                true,
                "اتصال به سرور کاوه‌نگار با موفقیت برقرار شد.",
                remainCredit,
                expireDateUtc,
                accountType);
        }
        catch (Exception ex)
        {
            return new KavenegarAccountInfoResult(false, $"خطا در ارتباط با کاوه‌نگار: {ex.Message}", 0m, null, null);
        }
    }

    public async Task<SmsDispatchResult> SendEventNotificationAsync(
        SmsEventNotificationRequest request,
        CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        if (!settings.IsEnabled || !IsEventEnabled(settings, request.EventType))
            return new SmsDispatchResult(true, true, "ارسال پیامک برای این رویداد غیرفعال است.");

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var party = await db.AccountParties
            .AsNoTracking()
            .Include(p => p.Individual)
            .Include(p => p.Organization)
            .FirstOrDefaultAsync(p => p.Id == request.RecipientPartyId, cancellationToken);

        if (party is null)
            return new SmsDispatchResult(false, true, "عضو/طرف حساب مرتبط یافت نشد.");

        var recipientName = ResolvePartyName(party);
        var rawPhone = party.PartyType == PartyType.Individual
            ? party.Individual?.PhoneNumber
            : party.Organization?.PhoneNumber;

        var template = ResolveTemplate(settings, request.EventType);
        var messageText = RenderTemplate(template, BuildTokens(
            name: recipientName,
            fundName: request.FundName,
            amount: request.Amount ?? 0m,
            balance: request.Balance ?? 0m,
            title: request.Title,
            dateText: FormatPersianDate(request.EventDateUtc ?? DateTime.UtcNow, includeTime: true),
            dueDateText: request.DueDateUtc.HasValue ? FormatPersianDate(request.DueDateUtc.Value, includeTime: false) : "—",
            daysLeft: "0",
            daysText: "امروز",
            trackingCode: request.TrackingCode,
            description: request.Description));

        return await DispatchAndPersistAsync(
            db,
            settings,
            party.Id,
            recipientName,
            rawPhone,
            messageText,
            request.EventType,
            request.RelatedTransactionId,
            request.RelatedScheduledTaskId,
            reminderOffsetDays: null,
            cancellationToken);
    }

    public async Task<SmsDispatchResult> SendManualSmsAsync(
        Guid? recipientPartyId,
        string recipientName,
        string phoneNumber,
        string messageText,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(messageText))
            return new SmsDispatchResult(false, false, "متن پیامک نمی‌تواند خالی باشد.");

        var settings = await GetSettingsAsync(cancellationToken);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        return await DispatchAndPersistAsync(
            db,
            settings,
            recipientPartyId,
            string.IsNullOrWhiteSpace(recipientName) ? "گیرنده دستی" : recipientName.Trim(),
            phoneNumber,
            messageText.Trim(),
            SmsEventType.Manual,
            relatedTransactionId: null,
            relatedScheduledTaskId: null,
            reminderOffsetDays: null,
            cancellationToken);
    }

    public async Task<IReadOnlyList<SmsDispatchResult>> SendBulkManualSmsAsync(
        IEnumerable<(Guid PartyId, string RecipientName, string PhoneNumber)> recipients,
        string messageTemplate,
        string fundName,
        CancellationToken cancellationToken = default)
    {
        var results = new List<SmsDispatchResult>();
        if (string.IsNullOrWhiteSpace(messageTemplate))
            return results;

        var settings = await GetSettingsAsync(cancellationToken);
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var cleanFundName = string.IsNullOrWhiteSpace(fundName) ? "صندوق قرض‌الحسنه" : fundName.Trim();
        var todayPersian = FormatPersianDate(DateTime.UtcNow, includeTime: false);

        foreach (var (partyId, recipientName, phone) in recipients)
        {
            var rendered = RenderTemplate(messageTemplate.Trim(), BuildTokens(
                name: recipientName,
                fundName: cleanFundName,
                amount: 0m,
                balance: 0m,
                title: "اطلاع‌رسانی صندوق",
                dateText: todayPersian,
                dueDateText: todayPersian,
                daysLeft: "0",
                daysText: "امروز",
                trackingCode: null,
                description: null));

            var result = await DispatchAndPersistAsync(
                db,
                settings,
                partyId,
                recipientName,
                phone,
                rendered,
                SmsEventType.Manual,
                relatedTransactionId: null,
                relatedScheduledTaskId: null,
                reminderOffsetDays: null,
                cancellationToken);

            results.Add(result);
        }

        return results;
    }

    public async Task<SmsReminderBatchResult> ProcessDueRemindersAsync(
        string fundName,
        bool onlyWhenStartupAutoEnabled = false,
        CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        if (!settings.IsEnabled)
            return new SmsReminderBatchResult(0, 0, 0, 0, "سرویس پیامک غیرفعال است.");

        if (onlyWhenStartupAutoEnabled && !settings.AutoSendDueRemindersOnStartup)
            return new SmsReminderBatchResult(0, 0, 0, 0, "ارسال خودکار یادآور در شروع برنامه غیرفعال است.");

        if (string.IsNullOrWhiteSpace(settings.ApiKey))
            return new SmsReminderBatchResult(0, 0, 0, 0, "کلید API کاوه‌نگار تنظیم نشده است.");

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var activeTasks = await db.ScheduledTasks
            .AsNoTracking()
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Individual)
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Organization)
            .Where(t => (t.TaskType == ScheduledTaskType.LoanInstallment || t.TaskType == ScheduledTaskType.MembershipFee)
                        && (t.Status == TaskExecutionStatus.Pending
                            || t.Status == TaskExecutionStatus.InProgress
                            || t.Status == TaskExecutionStatus.Overdue))
            .ToListAsync(cancellationToken);

        if (activeTasks.Count == 0)
            return new SmsReminderBatchResult(0, 0, 0, 0, "قسط یا حق عضویت سررسیددار فعالی یافت نشد.");

        var taskIds = activeTasks.Select(t => t.Id).ToList();

        var settledByTask = (await db.VirtualTransactions
                .AsNoTracking()
                .Where(v => v.ScheduledTaskId.HasValue
                            && taskIds.Contains(v.ScheduledTaskId.Value)
                            && v.Status == TransactionStatus.Posted
                            && TaskSettlingTypes.Contains(v.TransactionType))
                .Select(v => new { TaskId = v.ScheduledTaskId!.Value, v.Amount })
                .ToListAsync(cancellationToken))
            .GroupBy(x => x.TaskId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var sentLogsLookup = (await db.SmsLogs
                .AsNoTracking()
                .Where(l => l.RelatedScheduledTaskId.HasValue
                            && taskIds.Contains(l.RelatedScheduledTaskId.Value)
                            && l.ReminderOffsetDays.HasValue
                            && l.Status != SmsDeliveryStatus.Failed)
                .Select(l => new { TaskId = l.RelatedScheduledTaskId!.Value, l.EventType, Offset = l.ReminderOffsetDays!.Value })
                .ToListAsync(cancellationToken))
            .Select(x => (x.TaskId, x.EventType, x.Offset))
            .ToHashSet();

        var todayLocal = DateTime.Now.Date;
        var cleanFundName = string.IsNullOrWhiteSpace(fundName) ? "صندوق قرض‌الحسنه" : fundName.Trim();

        int sentCount = 0;
        int skippedCount = 0;
        int failedCount = 0;

        foreach (var task in activeTasks)
        {
            var expected = task.ExpectedAmount ?? 0m;
            var settled = settledByTask.GetValueOrDefault(task.Id, 0m);
            var remaining = expected - settled;
            if (remaining <= 0m)
                continue;

            var dueLocal = ToLocal(task.ScheduledAtUtc).Date;
            var daysDiff = (dueLocal - todayLocal).Days;

            SmsEventType? targetEvent = null;
            int offsetDays = 0;

            if (task.TaskType == ScheduledTaskType.LoanInstallment && settings.EnableInstallmentDueReminder)
            {
                if (daysDiff == 0 && settings.SendOnInstallmentDueDay)
                {
                    targetEvent = SmsEventType.InstallmentDueDayReminder;
                    offsetDays = 0;
                }
                else if (settings.InstallmentReminderDaysBefore > 0 && daysDiff == settings.InstallmentReminderDaysBefore)
                {
                    targetEvent = SmsEventType.InstallmentDueBeforeReminder;
                    offsetDays = settings.InstallmentReminderDaysBefore;
                }
            }
            else if (task.TaskType == ScheduledTaskType.MembershipFee && settings.EnableMembershipFeeDueReminder)
            {
                if (daysDiff == 0 && settings.SendOnMembershipFeeDueDay)
                {
                    targetEvent = SmsEventType.MembershipFeeDueDayReminder;
                    offsetDays = 0;
                }
                else if (settings.MembershipFeeReminderDaysBefore > 0 && daysDiff == settings.MembershipFeeReminderDaysBefore)
                {
                    targetEvent = SmsEventType.MembershipFeeDueBeforeReminder;
                    offsetDays = settings.MembershipFeeReminderDaysBefore;
                }
            }

            if (!targetEvent.HasValue)
                continue;

            if (sentLogsLookup.Contains((task.Id, targetEvent.Value, offsetDays)))
            {
                skippedCount++;
                continue;
            }

            var recipientName = ResolvePartyName(task.AssigneeParty);
            var rawPhone = task.AssigneeParty.PartyType == PartyType.Individual
                ? task.AssigneeParty.Individual?.PhoneNumber
                : task.AssigneeParty.Organization?.PhoneNumber;

            var template = targetEvent.Value is SmsEventType.InstallmentDueBeforeReminder or SmsEventType.InstallmentDueDayReminder
                ? settings.TemplateInstallmentDueReminder
                : settings.TemplateMembershipFeeDueReminder;

            var daysText = offsetDays == 0
                ? "امروز سررسید است"
                : $"{offsetDays} روز مانده تا سررسید";

            var messageText = RenderTemplate(template, BuildTokens(
                name: recipientName,
                fundName: cleanFundName,
                amount: remaining,
                balance: remaining,
                title: task.Title,
                dateText: FormatPersianDate(DateTime.UtcNow, includeTime: false),
                dueDateText: FormatPersianDate(task.ScheduledAtUtc, includeTime: false),
                daysLeft: offsetDays.ToString(CultureInfo.InvariantCulture),
                daysText: daysText,
                trackingCode: null,
                description: task.Notes ?? task.Title));

            var dispatch = await DispatchAndPersistAsync(
                db,
                settings,
                task.AssigneePartyId,
                recipientName,
                rawPhone,
                messageText,
                targetEvent.Value,
                relatedTransactionId: null,
                relatedScheduledTaskId: task.Id,
                reminderOffsetDays: offsetDays,
                cancellationToken);

            if (dispatch.Succeeded && !dispatch.Skipped)
            {
                sentCount++;
                sentLogsLookup.Add((task.Id, targetEvent.Value, offsetDays));
            }
            else if (dispatch.Skipped)
            {
                skippedCount++;
            }
            else
            {
                failedCount++;
            }
        }

        var summary = $"بررسی سررسید انجام شد: {sentCount} پیامک ارسال شد، {skippedCount} مورد تکراری/بدون شماره رد شد، {failedCount} خطا.";
        return new SmsReminderBatchResult(activeTasks.Count, sentCount, skippedCount, failedCount, summary);
    }

    public async Task<int> RefreshPendingStatusesAsync(
        IEnumerable<Guid>? logIds = null,
        CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        var apiKey = settings.ApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
            return 0;

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var query = db.SmsLogs
            .Where(l => l.KavenegarMessageId.HasValue
                        && (l.Status == SmsDeliveryStatus.Pending
                            || l.Status == SmsDeliveryStatus.Queued
                            || l.Status == SmsDeliveryStatus.SentToOperator));

        if (logIds is not null)
        {
            var idList = logIds.ToList();
            if (idList.Count > 0)
                query = db.SmsLogs.Where(l => idList.Contains(l.Id) && l.KavenegarMessageId.HasValue);
        }

        var logs = await query
            .OrderByDescending(l => l.CreatedAtUtc)
            .Take(200)
            .ToListAsync(cancellationToken);

        if (logs.Count == 0)
            return 0;

        var byMsgId = logs
            .Where(l => l.KavenegarMessageId.HasValue)
            .GroupBy(l => l.KavenegarMessageId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        int updatedCount = 0;
        var allMsgIds = byMsgId.Keys.ToList();

        foreach (var chunk in allMsgIds.Chunk(100))
        {
            var idsParam = string.Join(",", chunk);
            var url = $"{KavenegarBaseUrl}/{Uri.EscapeDataString(apiKey)}/sms/status.json?messageid={idsParam}";

            using var response = await SharedHttpClient.GetAsync(url, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var (retStatus, _) = ReadReturnHeader(root);
            if (!response.IsSuccessStatusCode || retStatus != 200)
                continue;

            if (!root.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("messageid", out var msgIdEl) || !msgIdEl.TryGetInt64(out var msgId))
                    continue;

                if (!byMsgId.TryGetValue(msgId, out var matchedLogs))
                    continue;

                int? kCode = entry.TryGetProperty("status", out var stEl) && stEl.TryGetInt32(out var code) ? code : null;
                string? kText = entry.TryGetProperty("statustext", out var txtEl) ? txtEl.GetString() : null;

                foreach (var log in matchedLogs)
                {
                    log.KavenegarStatusCode = kCode;
                    log.KavenegarStatusText = kText;
                    log.LastStatusCheckedAtUtc = DateTime.UtcNow;
                    if (kCode.HasValue)
                        log.Status = MapKavenegarStatus(kCode.Value);
                    updatedCount++;
                }
            }
        }

        if (updatedCount > 0)
            await db.SaveChangesAsync(cancellationToken);

        return updatedCount;
    }

    public async Task<SmsDispatchResult> ResendLogAsync(Guid logId, CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(cancellationToken);
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var original = await db.SmsLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == logId, cancellationToken);

        if (original is null)
            return new SmsDispatchResult(false, false, "رکورد پیامک مورد نظر یافت نشد.");

        return await DispatchAndPersistAsync(
            db,
            settings,
            original.RecipientPartyId,
            original.RecipientName,
            original.PhoneNumber,
            original.MessageText,
            original.EventType,
            original.RelatedTransactionId,
            original.RelatedScheduledTaskId,
            original.ReminderOffsetDays,
            cancellationToken);
    }

    public async Task<SmsLogQueryResult> QueryLogsAsync(
        string? quickSearch = null,
        SmsDeliveryStatus? statusFilter = null,
        SmsEventType? eventTypeFilter = null,
        int pageNumber = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();

        var baseQuery = db.SmsLogs.AsNoTracking();

        var deliveredOrSentCount = await baseQuery.CountAsync(
            l => l.Status == SmsDeliveryStatus.Delivered || l.Status == SmsDeliveryStatus.SentToOperator,
            cancellationToken);
        var queuedCount = await baseQuery.CountAsync(
            l => l.Status == SmsDeliveryStatus.Queued || l.Status == SmsDeliveryStatus.Pending,
            cancellationToken);
        var failedOrSkippedCount = await baseQuery.CountAsync(
            l => l.Status == SmsDeliveryStatus.Failed || l.Status == SmsDeliveryStatus.Undelivered || l.Status == SmsDeliveryStatus.Skipped,
            cancellationToken);

        var filtered = baseQuery;

        if (!string.IsNullOrWhiteSpace(quickSearch))
        {
            var term = quickSearch.Trim();
            filtered = filtered.Where(l =>
                l.RecipientName.Contains(term)
                || l.PhoneNumber.Contains(term)
                || l.MessageText.Contains(term)
                || (l.KavenegarStatusText != null && l.KavenegarStatusText.Contains(term))
                || (l.ErrorMessage != null && l.ErrorMessage.Contains(term)));
        }

        if (statusFilter.HasValue)
            filtered = filtered.Where(l => l.Status == statusFilter.Value);

        if (eventTypeFilter.HasValue)
            filtered = filtered.Where(l => l.EventType == eventTypeFilter.Value);

        var totalCount = await filtered.CountAsync(cancellationToken);
        var safePage = Math.Max(1, pageNumber);
        var safeSize = Math.Clamp(pageSize, 10, 200);

        var items = await filtered
            .OrderByDescending(l => l.CreatedAtUtc)
            .Skip((safePage - 1) * safeSize)
            .Take(safeSize)
            .ToListAsync(cancellationToken);

        return new SmsLogQueryResult(items, totalCount, deliveredOrSentCount, queuedCount, failedOrSkippedCount);
    }

    private async Task<SmsDispatchResult> DispatchAndPersistAsync(
        AccountingDbContext db,
        SmsSettings settings,
        Guid? recipientPartyId,
        string recipientName,
        string? rawPhoneNumber,
        string messageText,
        SmsEventType eventType,
        Guid? relatedTransactionId,
        Guid? relatedScheduledTaskId,
        int? reminderOffsetDays,
        CancellationToken cancellationToken)
    {
        var normalizedPhone = NormalizeIranianMobile(rawPhoneNumber);
        var log = new SmsLog
        {
            RecipientPartyId = recipientPartyId,
            RecipientName = string.IsNullOrWhiteSpace(recipientName) ? "نامشخص" : recipientName.Trim(),
            PhoneNumber = normalizedPhone ?? (rawPhoneNumber?.Trim() ?? "—"),
            MessageText = messageText.Length > 2000 ? messageText[..2000] : messageText,
            EventType = eventType,
            SenderLineNumber = settings.SenderLineNumber,
            RelatedTransactionId = relatedTransactionId,
            RelatedScheduledTaskId = relatedScheduledTaskId,
            ReminderOffsetDays = reminderOffsetDays,
            CreatedAtUtc = DateTime.UtcNow
        };

        if (normalizedPhone is null)
        {
            log.Status = SmsDeliveryStatus.Skipped;
            log.ErrorMessage = "شماره موبایل معتبر (09xxxxxxxxx) برای گیرنده ثبت نشده است.";
            db.SmsLogs.Add(log);
            await db.SaveChangesAsync(cancellationToken);
            return new SmsDispatchResult(false, true, log.ErrorMessage, log);
        }

        var apiKey = settings.ApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            log.Status = SmsDeliveryStatus.Failed;
            log.ErrorMessage = "کلید API کاوه‌نگار در تنظیمات وارد نشده است.";
            db.SmsLogs.Add(log);
            await db.SaveChangesAsync(cancellationToken);
            return new SmsDispatchResult(false, false, log.ErrorMessage, log);
        }

        try
        {
            var url = $"{KavenegarBaseUrl}/{Uri.EscapeDataString(apiKey)}/sms/send.json";
            var form = new Dictionary<string, string>
            {
                ["receptor"] = normalizedPhone,
                ["message"] = log.MessageText
            };

            if (!string.IsNullOrWhiteSpace(settings.SenderLineNumber))
                form["sender"] = settings.SenderLineNumber.Trim();

            using var content = new FormUrlEncodedContent(form);
            using var response = await SharedHttpClient.PostAsync(url, content, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var (retStatus, retMessage) = ReadReturnHeader(root);

            if (!response.IsSuccessStatusCode || retStatus != 200)
            {
                log.Status = SmsDeliveryStatus.Failed;
                log.KavenegarStatusCode = retStatus;
                log.KavenegarStatusText = retMessage;
                log.ErrorMessage = $"خطای کاوه‌نگار ({retStatus}): {retMessage}";
                db.SmsLogs.Add(log);
                await db.SaveChangesAsync(cancellationToken);
                return new SmsDispatchResult(false, false, log.ErrorMessage, log);
            }

            if (root.TryGetProperty("entries", out var entries)
                && entries.ValueKind == JsonValueKind.Array
                && entries.GetArrayLength() > 0)
            {
                var first = entries[0];
                if (first.TryGetProperty("messageid", out var msgIdEl) && msgIdEl.TryGetInt64(out var msgId))
                    log.KavenegarMessageId = msgId;

                if (first.TryGetProperty("status", out var stEl) && stEl.TryGetInt32(out var stCode))
                {
                    log.KavenegarStatusCode = stCode;
                    log.Status = MapKavenegarStatus(stCode);
                }
                else
                {
                    log.Status = SmsDeliveryStatus.Queued;
                }

                if (first.TryGetProperty("statustext", out var stTextEl))
                    log.KavenegarStatusText = stTextEl.GetString();

                if (first.TryGetProperty("sender", out var senderEl) && !string.IsNullOrWhiteSpace(senderEl.GetString()))
                    log.SenderLineNumber = senderEl.GetString();

                if (first.TryGetProperty("cost", out var costEl))
                    log.Cost = ReadDecimal(costEl);
            }
            else
            {
                log.Status = SmsDeliveryStatus.Queued;
                log.KavenegarStatusText = retMessage;
            }

            log.SentAtUtc = DateTime.UtcNow;
            db.SmsLogs.Add(log);
            await db.SaveChangesAsync(cancellationToken);
            return new SmsDispatchResult(true, false, "پیامک با موفقیت به کاوه‌نگار ارسال شد.", log);
        }
        catch (Exception ex)
        {
            log.Status = SmsDeliveryStatus.Failed;
            log.ErrorMessage = $"خطا در ارسال به کاوه‌نگار: {ex.Message}";
            db.SmsLogs.Add(log);
            await db.SaveChangesAsync(cancellationToken);
            return new SmsDispatchResult(false, false, log.ErrorMessage, log);
        }
    }

    private static bool IsEventEnabled(SmsSettings settings, SmsEventType eventType) => eventType switch
    {
        SmsEventType.Manual => true,
        SmsEventType.MemberCreated => settings.SendOnMemberCreated,
        SmsEventType.Deposit => settings.SendOnDeposit,
        SmsEventType.Withdrawal => settings.SendOnWithdrawal,
        SmsEventType.LoanDisbursed => settings.SendOnLoanDisbursed,
        SmsEventType.InstallmentCollected => settings.SendOnInstallmentCollected,
        SmsEventType.MembershipFeeCreated => settings.SendOnMembershipFeeCreated,
        SmsEventType.MembershipFeeCollected => settings.SendOnMembershipFeeCollected,
        SmsEventType.RealTransaction => settings.SendOnRealTransaction,
        SmsEventType.InstallmentDueBeforeReminder => settings.EnableInstallmentDueReminder,
        SmsEventType.InstallmentDueDayReminder => settings.EnableInstallmentDueReminder && settings.SendOnInstallmentDueDay,
        SmsEventType.MembershipFeeDueBeforeReminder => settings.EnableMembershipFeeDueReminder,
        SmsEventType.MembershipFeeDueDayReminder => settings.EnableMembershipFeeDueReminder && settings.SendOnMembershipFeeDueDay,
        _ => false
    };

    private static string ResolveTemplate(SmsSettings settings, SmsEventType eventType) => eventType switch
    {
        SmsEventType.MemberCreated => settings.TemplateMemberCreated,
        SmsEventType.Deposit => settings.TemplateDeposit,
        SmsEventType.Withdrawal => settings.TemplateWithdrawal,
        SmsEventType.LoanDisbursed => settings.TemplateLoanDisbursed,
        SmsEventType.InstallmentCollected => settings.TemplateInstallmentCollected,
        SmsEventType.MembershipFeeCreated => settings.TemplateMembershipFeeCreated,
        SmsEventType.MembershipFeeCollected => settings.TemplateMembershipFeeCollected,
        SmsEventType.RealTransaction => settings.TemplateRealTransaction,
        SmsEventType.InstallmentDueBeforeReminder or SmsEventType.InstallmentDueDayReminder => settings.TemplateInstallmentDueReminder,
        SmsEventType.MembershipFeeDueBeforeReminder or SmsEventType.MembershipFeeDueDayReminder => settings.TemplateMembershipFeeDueReminder,
        _ => string.Empty
    };

    public static string RenderSamplePreview(string? template, string? fundName, SmsEventType? eventType = null)
    {
        if (string.IsNullOrWhiteSpace(template))
            return string.Empty;

        var titleSample = eventType switch
        {
            SmsEventType.LoanDisbursed => "وام ضروری قرض‌الحسنه",
            SmsEventType.InstallmentCollected or SmsEventType.InstallmentDueBeforeReminder or SmsEventType.InstallmentDueDayReminder => "قسط سوم وام ضروری",
            SmsEventType.MembershipFeeCreated or SmsEventType.MembershipFeeCollected or SmsEventType.MembershipFeeDueBeforeReminder or SmsEventType.MembershipFeeDueDayReminder => "حق عضویت آذر ۱۴۰۵",
            _ => "پس‌انداز قرض‌الحسنه"
        };

        return RenderTemplate(template, BuildTokens(
            name: "علی رضایی",
            fundName: fundName,
            amount: 5_000_000m,
            balance: 18_500_000m,
            title: titleSample,
            dateText: FormatPersianDate(DateTime.UtcNow, includeTime: true),
            dueDateText: FormatPersianDate(DateTime.UtcNow.AddDays(3), includeTime: false),
            daysLeft: "3",
            daysText: "۳ روز مانده تا سررسید",
            trackingCode: "482910",
            description: "واریز وجه به حساب صندوق"));
    }

    private static Dictionary<string, string> BuildTokens(
        string name,
        string? fundName,
        decimal amount,
        decimal balance,
        string? title,
        string dateText,
        string dueDateText,
        string daysLeft,
        string daysText,
        string? trackingCode,
        string? description)
    {
        var cleanFund = string.IsNullOrWhiteSpace(fundName) ? "صندوق قرض‌الحسنه" : fundName.Trim();
        var formattedAmount = amount.ToString("N0", CultureInfo.InvariantCulture);
        var formattedBalance = balance.ToString("N0", CultureInfo.InvariantCulture);
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? "عملیات مالی" : title.Trim();
        var cleanTracking = string.IsNullOrWhiteSpace(trackingCode) ? "—" : trackingCode.Trim();
        var cleanDesc = string.IsNullOrWhiteSpace(description) ? cleanTitle : description.Trim();

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // برچسب‌های فارسی
            ["نام"] = name,
            ["صندوق"] = cleanFund,
            ["مبلغ"] = formattedAmount,
            ["موجودی"] = formattedBalance,
            ["مانده"] = formattedBalance,
            ["عنوان"] = cleanTitle,
            ["تاریخ"] = dateText,
            ["سررسید"] = dueDateText,
            ["وضعیت_سررسید"] = daysText,
            ["روزها"] = daysText,
            ["روز_مانده"] = daysLeft,
            ["شماره_پیگیری"] = cleanTracking,
            ["توضیحات"] = cleanDesc,

            // حفظ سازگاری با برچسب‌های انگلیسی قبلی
            ["Name"] = name,
            ["FundName"] = cleanFund,
            ["Amount"] = formattedAmount,
            ["Balance"] = formattedBalance,
            ["Title"] = cleanTitle,
            ["Date"] = dateText,
            ["DueDate"] = dueDateText,
            ["DaysText"] = daysText,
            ["DaysLeft"] = daysLeft,
            ["TrackingCode"] = cleanTracking,
            ["Description"] = cleanDesc
        };
    }

    private static string RenderTemplate(string template, IReadOnlyDictionary<string, string> tokens)
    {
        var result = template;
        foreach (var (key, value) in tokens)
        {
            result = result.Replace("{" + key + "}", value, StringComparison.OrdinalIgnoreCase);
        }
        return result;
    }

    private static string FallbackTemplate(string? candidate, string defaultTemplate) =>
        string.IsNullOrWhiteSpace(candidate) ? defaultTemplate : candidate.Trim();

    public static string? NormalizeIranianMobile(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var digitsOnly = NormalizeDigits(raw)
            .Replace(" ", "")
            .Replace("-", "")
            .Replace("(", "")
            .Replace(")", "")
            .Replace(".", "");

        if (digitsOnly.StartsWith("+98", StringComparison.Ordinal))
            digitsOnly = "0" + digitsOnly[3..];
        else if (digitsOnly.StartsWith("0098", StringComparison.Ordinal))
            digitsOnly = "0" + digitsOnly[4..];
        else if (digitsOnly.StartsWith("98", StringComparison.Ordinal) && digitsOnly.Length == 12)
            digitsOnly = "0" + digitsOnly[2..];
        else if (digitsOnly.StartsWith("9", StringComparison.Ordinal) && digitsOnly.Length == 10)
            digitsOnly = "0" + digitsOnly;

        return Regex.IsMatch(digitsOnly, @"^09\d{9}$") ? digitsOnly : null;
    }

    private static SmsDeliveryStatus MapKavenegarStatus(int code) => code switch
    {
        1 or 2 => SmsDeliveryStatus.Queued,
        4 or 5 => SmsDeliveryStatus.SentToOperator,
        10 => SmsDeliveryStatus.Delivered,
        11 or 14 => SmsDeliveryStatus.Undelivered,
        13 => SmsDeliveryStatus.Cancelled,
        6 or 100 => SmsDeliveryStatus.Failed,
        _ => SmsDeliveryStatus.Pending
    };

    private static (int Status, string Message) ReadReturnHeader(JsonElement root)
    {
        if (root.TryGetProperty("return", out var ret) && ret.ValueKind == JsonValueKind.Object)
        {
            var status = ret.TryGetProperty("status", out var sEl) && sEl.TryGetInt32(out var st) ? st : 0;
            var msg = ret.TryGetProperty("message", out var mEl) ? mEl.GetString() ?? string.Empty : string.Empty;
            return (status, msg);
        }
        return (0, "پاسخ نامعتبر از سرویس کاوه‌نگار");
    }

    private static decimal? ReadDecimal(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Number when el.TryGetDecimal(out var dec) => dec,
        JsonValueKind.String when decimal.TryParse(el.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null
    };

    private static string ResolvePartyName(AccountParty party) => party.PartyType switch
    {
        PartyType.Individual when party.Individual is not null => $"{party.Individual.FirstName} {party.Individual.LastName}".Trim(),
        PartyType.Organization when party.Organization is not null => party.Organization.LegalName.Trim(),
        _ => $"عضو {party.Id.ToString()[..6]}"
    };

    private static DateTime ToLocal(DateTime utcOrLocal) => utcOrLocal.Kind switch
    {
        DateTimeKind.Utc => utcOrLocal.ToLocalTime(),
        DateTimeKind.Unspecified => DateTime.SpecifyKind(utcOrLocal, DateTimeKind.Utc).ToLocalTime(),
        _ => utcOrLocal
    };

    private static string FormatPersianDate(DateTime utcOrLocal, bool includeTime)
    {
        var local = ToLocal(utcOrLocal);
        if (local < PersianCalendar.MinSupportedDateTime || local > PersianCalendar.MaxSupportedDateTime)
            return "—";

        var y = PersianCalendar.GetYear(local);
        var m = PersianCalendar.GetMonth(local);
        var d = PersianCalendar.GetDayOfMonth(local);
        var date = $"{y:0000}/{m:00}/{d:00}";
        return includeTime ? $"{date} {local:HH:mm}" : date;
    }

    private static string NormalizeDigits(string value)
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
