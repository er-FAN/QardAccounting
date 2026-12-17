using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Accounting.Core.Models;
using Accounting.Core.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Core.Services;

public sealed record ScheduledTaskProgress(
    ScheduledTask Task,
    decimal SettledAmount,
    decimal RemainingAmount);

/// <summary>
/// Application service managing hierarchical and standalone <see cref="ScheduledTask"/>s:
/// loans (<see cref="ScheduledTaskType.LoanParent"/>), installments (<see cref="ScheduledTaskType.LoanInstallment"/>),
/// membership fees (<see cref="ScheduledTaskType.MembershipFee"/>), overpayment refunds, and general tasks.
/// </summary>
public interface IScheduledTaskService
{
    /// <summary>
    /// Atomically creates a parent loan task and <paramref name="installmentCount"/> child installment tasks
    /// whose expected amounts sum exactly to <paramref name="principalAmount"/>.
    /// </summary>
    Task<ScheduledTask> CreateLoanWithInstallmentsAsync(
        Guid borrowerPartyId,
        string loanTitle,
        decimal principalAmount,
        int installmentCount,
        DateTime firstInstallmentDueUtc,
        int intervalDays = 30,
        string? notes = null,
        bool usePersianMonthlySchedule = false,
        CancellationToken cancellationToken = default);

    Task<ScheduledTask> CreateTaskAsync(
        ScheduledTask task,
        CancellationToken cancellationToken = default);

    Task<ScheduledTask> UpdateTaskAsync(
        Guid taskId,
        string title,
        DateTime scheduledAtUtc,
        decimal? expectedAmount,
        string? notes = null,
        CancellationToken cancellationToken = default);

    Task<ScheduledTask?> GetByIdAsync(Guid taskId, CancellationToken cancellationToken = default);

    Task<ScheduledTaskProgress> GetProgressAsync(Guid taskId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScheduledTask>> SearchAsync(
        Guid? assigneePartyId = null,
        ScheduledTaskType? taskType = null,
        TaskExecutionStatus? status = null,
        Guid? parentTaskId = null,
        DateTime? dueFromUtc = null,
        DateTime? dueToUtc = null,
        CancellationToken cancellationToken = default);

    Task<int> MarkOverdueTasksAsync(DateTime? asOfUtc = null, CancellationToken cancellationToken = default);

    Task CancelTaskAsync(Guid taskId, string? reason = null, CancellationToken cancellationToken = default);
}

public class ScheduledTaskService : IScheduledTaskService
{
    private static readonly VirtualTransactionType[] TaskSettlingTypes =
    {
        VirtualTransactionType.AllocationFromUnallocated,
        VirtualTransactionType.VirtualTransfer,
        VirtualTransactionType.OutboundFromVirtual
    };

    private readonly IUnitOfWork _unitOfWork;
    private readonly VirtualLedger _ledger;

    public ScheduledTaskService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
        _ledger = new VirtualLedger(unitOfWork);
    }

    public async Task<ScheduledTask> CreateLoanWithInstallmentsAsync(
        Guid borrowerPartyId,
        string loanTitle,
        decimal principalAmount,
        int installmentCount,
        DateTime firstInstallmentDueUtc,
        int intervalDays = 30,
        string? notes = null,
        bool usePersianMonthlySchedule = false,
        CancellationToken cancellationToken = default)
    {
        var (parentLoan, installments) = BuildLoanEntities(
            borrowerPartyId,
            loanTitle,
            principalAmount,
            installmentCount,
            firstInstallmentDueUtc,
            intervalDays,
            notes,
            usePersianMonthlySchedule);

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        await EnsureActivePartyAsync(_unitOfWork, borrowerPartyId, cancellationToken);

        await _unitOfWork.ScheduledTasks.AddAsync(parentLoan, cancellationToken);
        await _unitOfWork.ScheduledTasks.AddRangeAsync(installments, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);

        return parentLoan;
    }

    internal static (ScheduledTask ParentLoan, List<ScheduledTask> Installments) BuildLoanEntities(
        Guid borrowerPartyId,
        string loanTitle,
        decimal principalAmount,
        int installmentCount,
        DateTime firstInstallmentDueUtc,
        int intervalDays = 30,
        string? notes = null,
        bool usePersianMonthlySchedule = false)
    {
        if (string.IsNullOrWhiteSpace(loanTitle))
            throw new ArgumentException("عنوان وام الزامی است.", nameof(loanTitle));

        if (principalAmount <= 0m)
            throw new ArgumentException("مبلغ اصل وام باید بزرگ‌تر از صفر باشد.", nameof(principalAmount));

        if (installmentCount is < 1 or > 360)
            throw new ArgumentException("تعداد اقساط باید بین ۱ تا ۳۶۰ باشد.", nameof(installmentCount));

        if (!usePersianMonthlySchedule && intervalDays is < 1 or > 3650)
            throw new ArgumentException("فاصله بین اقساط باید بین ۱ تا ۳۶۵۰ روز باشد.", nameof(intervalDays));

        var normalizedTitle = loanTitle.Trim();
        var normalizedNotes = Clean(notes);
        var baseDueUtc = EnsureUtc(firstInstallmentDueUtc);
        var isUtcNoonSentinel = baseDueUtc.Hour == 12
            && baseDueUtc.Minute == 0
            && baseDueUtc.Second == 0
            && baseDueUtc.Millisecond == 0;
        var persianCalendar = usePersianMonthlySchedule ? new PersianCalendar() : null;
        var baseLocal = usePersianMonthlySchedule && !isUtcNoonSentinel ? baseDueUtc.ToLocalTime() : default;

        var parentLoan = new ScheduledTask
        {
            Title = normalizedTitle,
            TaskType = ScheduledTaskType.LoanParent,
            CreationSource = TaskCreationSource.UpfrontBatch,
            ParentTaskId = null,
            AssigneePartyId = borrowerPartyId,
            ScheduledAtUtc = baseDueUtc,
            ExpectedAmount = principalAmount,
            Status = TaskExecutionStatus.Pending,
            Notes = normalizedNotes
        };

        var perInstallment = Math.Floor(principalAmount / installmentCount);
        var remainder = principalAmount - (perInstallment * installmentCount);
        var installments = new List<ScheduledTask>(installmentCount);

        for (var i = 1; i <= installmentCount; i++)
        {
            var installmentAmount = i == installmentCount
                ? perInstallment + remainder
                : perInstallment;

            DateTime dueUtc;
            if (persianCalendar is not null)
            {
                dueUtc = isUtcNoonSentinel
                    ? DateTime.SpecifyKind(persianCalendar.AddMonths(baseDueUtc, i - 1), DateTimeKind.Utc)
                    : EnsureUtc(DateTime.SpecifyKind(persianCalendar.AddMonths(baseLocal, i - 1), DateTimeKind.Local));
            }
            else
            {
                dueUtc = baseDueUtc.AddDays((i - 1) * intervalDays);
            }

            var child = new ScheduledTask
            {
                Title = $"{normalizedTitle} - قسط {i} از {installmentCount}",
                TaskType = ScheduledTaskType.LoanInstallment,
                CreationSource = TaskCreationSource.UpfrontBatch,
                ParentTaskId = parentLoan.Id,
                AssigneePartyId = borrowerPartyId,
                ScheduledAtUtc = dueUtc,
                ExpectedAmount = installmentAmount,
                Status = TaskExecutionStatus.Pending,
                Notes = normalizedNotes
            };

            installments.Add(child);
            parentLoan.ChildTasks.Add(child);
        }

        return (parentLoan, installments);
    }

    public async Task<ScheduledTask> CreateTaskAsync(
        ScheduledTask task,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);

        if (string.IsNullOrWhiteSpace(task.Title))
            throw new ArgumentException("عنوان وظیفه الزامی است.", nameof(task));

        if (!Enum.IsDefined(task.TaskType))
            throw new ArgumentException("نوع وظیفه نامعتبر است.", nameof(task));

        if (!Enum.IsDefined(task.CreationSource))
            throw new ArgumentException("منبع ایجاد وظیفه نامعتبر است.", nameof(task));

        if (task.ExpectedAmount.HasValue && task.ExpectedAmount.Value <= 0m)
            throw new ArgumentException("مبلغ مورد انتظار باید بزرگ‌تر از صفر باشد.", nameof(task));

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        await EnsureActivePartyAsync(task.AssigneePartyId, cancellationToken);

        if (task.ParentTaskId.HasValue)
        {
            var parent = await _unitOfWork.ScheduledTasks.GetByIdAsync(task.ParentTaskId.Value, cancellationToken)
                ?? throw new KeyNotFoundException($"وظیفه والد با شناسه {task.ParentTaskId} یافت نشد.");

            if (parent.Status == TaskExecutionStatus.Cancelled)
                throw new InvalidOperationException("امکان افزودن زیرمجموعه به وظیفه لغوشده وجود ندارد.");
        }

        if (task.Id == Guid.Empty)
            task.Id = Guid.NewGuid();

        task.Title = task.Title.Trim();
        task.Notes = Clean(task.Notes);
        task.ScheduledAtUtc = EnsureUtc(task.ScheduledAtUtc);
        task.Status = TaskExecutionStatus.Pending;
        task.CompletedAtUtc = null;

        await _unitOfWork.ScheduledTasks.AddAsync(task, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (task.ParentTaskId.HasValue)
            await _ledger.RefreshParentTaskStatusAsync(task.ParentTaskId.Value, cancellationToken);

        await dbTransaction.CommitAsync(cancellationToken);
        return task;
    }

    public async Task<ScheduledTask> UpdateTaskAsync(
        Guid taskId,
        string title,
        DateTime scheduledAtUtc,
        decimal? expectedAmount,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("عنوان وظیفه الزامی است.", nameof(title));

        if (expectedAmount.HasValue && expectedAmount.Value <= 0m)
            throw new ArgumentException("مبلغ مورد انتظار باید بزرگ‌تر از صفر باشد.", nameof(expectedAmount));

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        var stored = await _unitOfWork.ScheduledTasks.GetByIdAsync(taskId, cancellationToken)
            ?? throw new KeyNotFoundException($"وظیفه با شناسه {taskId} یافت نشد.");

        if (stored.Status == TaskExecutionStatus.Cancelled)
            throw new InvalidOperationException("وظیفه لغوشده قابل ویرایش نیست.");

        if (stored.TaskType == ScheduledTaskType.LoanParent)
        {
            var hasActiveChildren = await _unitOfWork.ScheduledTasks.Query()
                .AnyAsync(t => t.ParentTaskId == taskId && t.Status != TaskExecutionStatus.Cancelled, cancellationToken);

            if (hasActiveChildren && expectedAmount != stored.ExpectedAmount)
                throw new InvalidOperationException(
                    "مبلغ کل وام دارای اقساط را نمی‌توان مستقیماً تغییر داد؛ برای تغییر مبلغ، اقساط را ویرایش یا وام را لغو کنید.");
        }
        else
        {
            var settled = await GetSettledAmountAsync(taskId, cancellationToken);
            if (settled > 0m && (!expectedAmount.HasValue || expectedAmount.Value < settled))
                throw new InvalidOperationException(
                    $"مبلغ مورد انتظار نمی‌تواند خالی یا کمتر از مبلغ تسویه‌شده ({settled:N0}) باشد.");
        }

        var normalizedDueUtc = EnsureUtc(scheduledAtUtc);
        var todayStartUtc = GetLocalDayStartUtc();
        if (stored.Status == TaskExecutionStatus.Overdue && normalizedDueUtc >= todayStartUtc)
            stored.Status = TaskExecutionStatus.Pending;

        stored.Title = title.Trim();
        stored.ScheduledAtUtc = normalizedDueUtc;
        stored.ExpectedAmount = expectedAmount;
        stored.Notes = Clean(notes);

        _unitOfWork.ScheduledTasks.Update(stored);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _ledger.RefreshTaskStatusAsync(stored.Id, cancellationToken);

        await dbTransaction.CommitAsync(cancellationToken);
        return stored;
    }

    public async Task<ScheduledTask?> GetByIdAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        return await _unitOfWork.ScheduledTasks.Query()
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Individual)
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Organization)
            .Include(t => t.ParentTask)
            .Include(t => t.ChildTasks)
            .FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken);
    }

    public async Task<ScheduledTaskProgress> GetProgressAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var task = await GetByIdAsync(taskId, cancellationToken)
            ?? throw new KeyNotFoundException($"وظیفه با شناسه {taskId} یافت نشد.");

        decimal settled;
        if (task.TaskType == ScheduledTaskType.LoanParent && task.ChildTasks.Count > 0)
        {
            var childIds = task.ChildTasks.Select(c => c.Id).ToList();
            var childAmounts = await _unitOfWork.VirtualTransactions.Query()
                .Where(v => v.ScheduledTaskId != null
                            && childIds.Contains(v.ScheduledTaskId.Value)
                            && v.Status == TransactionStatus.Posted
                            && TaskSettlingTypes.Contains(v.TransactionType))
                .Select(v => v.Amount)
                .ToListAsync(cancellationToken);
            settled = childAmounts.Sum();
        }
        else
        {
            settled = await GetSettledAmountAsync(taskId, cancellationToken);
        }

        var remaining = task.ExpectedAmount.HasValue
            ? Math.Max(0m, task.ExpectedAmount.Value - settled)
            : 0m;

        return new ScheduledTaskProgress(task, settled, remaining);
    }

    public async Task<IReadOnlyList<ScheduledTask>> SearchAsync(
        Guid? assigneePartyId = null,
        ScheduledTaskType? taskType = null,
        TaskExecutionStatus? status = null,
        Guid? parentTaskId = null,
        DateTime? dueFromUtc = null,
        DateTime? dueToUtc = null,
        CancellationToken cancellationToken = default)
    {
        var q = _unitOfWork.ScheduledTasks.Query()
            .AsNoTracking()
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Individual)
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Organization)
            .Include(t => t.ParentTask)
            .AsQueryable();

        if (assigneePartyId.HasValue)
            q = q.Where(t => t.AssigneePartyId == assigneePartyId.Value);

        if (taskType.HasValue)
            q = q.Where(t => t.TaskType == taskType.Value);

        if (status.HasValue)
            q = q.Where(t => t.Status == status.Value);

        if (parentTaskId.HasValue)
            q = q.Where(t => t.ParentTaskId == parentTaskId.Value);

        if (dueFromUtc.HasValue)
            q = q.Where(t => t.ScheduledAtUtc >= EnsureUtc(dueFromUtc.Value));

        if (dueToUtc.HasValue)
            q = q.Where(t => t.ScheduledAtUtc <= EnsureUtc(dueToUtc.Value));

        return await q
            .OrderBy(t => t.ScheduledAtUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> MarkOverdueTasksAsync(DateTime? asOfUtc = null, CancellationToken cancellationToken = default)
    {
        var cutoff = GetLocalDayStartUtc(asOfUtc);

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        var candidates = await _unitOfWork.ScheduledTasks.Query()
            .Where(t => t.TaskType != ScheduledTaskType.LoanParent
                        && (t.Status == TaskExecutionStatus.Pending || t.Status == TaskExecutionStatus.InProgress)
                        && t.ScheduledAtUtc < cutoff)
            .ToListAsync(cancellationToken);

        foreach (var task in candidates)
        {
            task.Status = TaskExecutionStatus.Overdue;
            _unitOfWork.ScheduledTasks.Update(task);
        }

        if (candidates.Count > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            var parentIds = candidates
                .Where(t => t.ParentTaskId.HasValue)
                .Select(t => t.ParentTaskId!.Value)
                .Distinct()
                .ToList();

            foreach (var parentId in parentIds)
                await _ledger.RefreshParentTaskStatusAsync(parentId, cancellationToken);
        }

        await dbTransaction.CommitAsync(cancellationToken);
        return candidates.Count;
    }

    public async Task CancelTaskAsync(Guid taskId, string? reason = null, CancellationToken cancellationToken = default)
    {
        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        var task = await _unitOfWork.ScheduledTasks.Query()
            .Include(t => t.ChildTasks)
            .FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken)
            ?? throw new KeyNotFoundException($"وظیفه با شناسه {taskId} یافت نشد.");

        if (task.Status == TaskExecutionStatus.Cancelled)
            throw new InvalidOperationException("این وظیفه قبلاً لغو شده است.");

        if (task.Status == TaskExecutionStatus.Completed)
            throw new InvalidOperationException("وظیفه تکمیل‌شده قابل لغو نیست.");

        var settled = await GetSettledAmountAsync(taskId, cancellationToken);
        if (settled > 0m)
            throw new InvalidOperationException(
                "برای این وظیفه مبلغی پرداخت/تخصیص شده است؛ ابتدا حرکات مجازی مرتبط را برگشت بزنید.");

        if (task.ChildTasks.Count > 0)
        {
            foreach (var child in task.ChildTasks)
            {
                if (child.Status == TaskExecutionStatus.Cancelled)
                    continue;

                if (child.Status == TaskExecutionStatus.Completed)
                    throw new InvalidOperationException(
                        $"زیرمجموعه «{child.Title}» تکمیل شده و قابل لغو نیست.");

                var childSettled = await GetSettledAmountAsync(child.Id, cancellationToken);
                if (childSettled > 0m)
                    throw new InvalidOperationException(
                        $"زیرمجموعه «{child.Title}» دارای پرداخت ثبت‌شده است و قابل لغو نیست.");

                child.Status = TaskExecutionStatus.Cancelled;
                child.CompletedAtUtc = null;
                if (!string.IsNullOrWhiteSpace(reason))
                    child.Notes = Clean(reason);
                _unitOfWork.ScheduledTasks.Update(child);
            }
        }

        task.Status = TaskExecutionStatus.Cancelled;
        task.CompletedAtUtc = null;
        if (!string.IsNullOrWhiteSpace(reason))
            task.Notes = Clean(reason);

        _unitOfWork.ScheduledTasks.Update(task);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (task.ParentTaskId.HasValue)
            await _ledger.RefreshParentTaskStatusAsync(task.ParentTaskId.Value, cancellationToken);

        await dbTransaction.CommitAsync(cancellationToken);
    }

    private Task EnsureActivePartyAsync(Guid partyId, CancellationToken cancellationToken) =>
        EnsureActivePartyAsync(_unitOfWork, partyId, cancellationToken);

    internal static async Task EnsureActivePartyAsync(
        IUnitOfWork unitOfWork,
        Guid partyId,
        CancellationToken cancellationToken)
    {
        var party = await unitOfWork.AccountParties.GetByIdAsync(partyId, cancellationToken)
            ?? throw new KeyNotFoundException($"طرف حساب با شناسه {partyId} یافت نشد.");

        if (!party.IsActive)
            throw new InvalidOperationException("طرف حساب انتخاب‌شده غیرفعال است.");
    }

    private async Task<decimal> GetSettledAmountAsync(Guid taskId, CancellationToken cancellationToken)
    {
        var amounts = await _unitOfWork.VirtualTransactions.Query()
            .Where(v => v.ScheduledTaskId == taskId
                        && v.Status == TransactionStatus.Posted
                        && TaskSettlingTypes.Contains(v.TransactionType))
            .Select(v => v.Amount)
            .ToListAsync(cancellationToken);

        return amounts.Sum();
    }

    private static DateTime GetLocalDayStartUtc(DateTime? referenceUtc = null)
    {
        var localDate = EnsureUtc(referenceUtc ?? DateTime.UtcNow).ToLocalTime().Date;
        return DateTime.SpecifyKind(localDate, DateTimeKind.Local).ToUniversalTime();
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
