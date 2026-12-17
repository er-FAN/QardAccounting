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

public sealed record MembershipFeeBatchRequest(
    IReadOnlyCollection<Guid> TargetPartyIds,
    string Title,
    MembershipFeeType FeeType,
    decimal Amount,
    DateTime DueDateUtc,
    int? PeriodYear = null,
    int? PeriodMonth = null,
    string? PeriodTitle = null,
    string? Notes = null,
    bool SkipDuplicatePeriod = true,
    TaskCreationSource CreationSource = TaskCreationSource.UpfrontBatch);

public sealed record MembershipFeeBatchResult(
    int CreatedCount,
    int SkippedCount,
    IReadOnlyList<ScheduledTask> CreatedTasks);

/// <summary>
/// Application service managing hierarchical and standalone <see cref="ScheduledTask"/>s:
/// loans (<see cref="ScheduledTaskType.LoanParent"/>), installments (<see cref="ScheduledTaskType.LoanInstallment"/>),
/// membership fees (<see cref="ScheduledTaskType.MembershipFee"/>), overpayment refunds, and general tasks.
/// </summary>
public interface IScheduledTaskService
{
    /// <summary>
    /// Atomically creates a parent loan (both <see cref="ScheduledTask"/> and <see cref="Loan"/>)
    /// and <paramref name="installmentCount"/> child installments (<see cref="ScheduledTask"/> and <see cref="LoanInstallment"/>)
    /// whose scheduled amounts sum exactly to principal plus admin fee.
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
        decimal adminFeePercent = 0m,
        string? guarantorName = null,
        string? collateralDescription = null,
        CancellationToken cancellationToken = default);

    Task<ScheduledTask> CreateTaskAsync(
        ScheduledTask task,
        CancellationToken cancellationToken = default);

    Task<MembershipFeeBatchResult> CreateMembershipFeesBatchAsync(
        MembershipFeeBatchRequest request,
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
        decimal adminFeePercent = 0m,
        string? guarantorName = null,
        string? collateralDescription = null,
        CancellationToken cancellationToken = default)
    {
        var (parentLoan, loanDetail, installments, installmentDetails) = BuildLoanGraph(
            borrowerPartyId,
            loanTitle,
            principalAmount,
            installmentCount,
            firstInstallmentDueUtc,
            intervalDays,
            notes,
            usePersianMonthlySchedule,
            adminFeePercent,
            guarantorName,
            collateralDescription);

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        await EnsureActivePartyAsync(_unitOfWork, borrowerPartyId, cancellationToken);

        await _unitOfWork.ScheduledTasks.AddAsync(parentLoan, cancellationToken);
        await _unitOfWork.Loans.AddAsync(loanDetail, cancellationToken);
        await _unitOfWork.ScheduledTasks.AddRangeAsync(installments, cancellationToken);
        await _unitOfWork.LoanInstallments.AddRangeAsync(installmentDetails, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);

        return parentLoan;
    }

    internal static (
        ScheduledTask ParentLoan,
        Loan LoanDetail,
        List<ScheduledTask> Installments,
        List<LoanInstallment> InstallmentDetails) BuildLoanGraph(
        Guid borrowerPartyId,
        string loanTitle,
        decimal principalAmount,
        int installmentCount,
        DateTime firstInstallmentDueUtc,
        int intervalDays = 30,
        string? notes = null,
        bool usePersianMonthlySchedule = false,
        decimal adminFeePercent = 0m,
        string? guarantorName = null,
        string? collateralDescription = null)
    {
        if (string.IsNullOrWhiteSpace(loanTitle))
            throw new ArgumentException("عنوان وام الزامی است.", nameof(loanTitle));

        if (principalAmount <= 0m)
            throw new ArgumentException("مبلغ اصل وام باید بزرگ‌تر از صفر باشد.", nameof(principalAmount));

        if (adminFeePercent is < 0m or > 100m)
            throw new ArgumentException("درصد کارمزد باید بین ۰ تا ۱۰۰ باشد.", nameof(adminFeePercent));

        if (installmentCount is < 1 or > 360)
            throw new ArgumentException("تعداد اقساط باید بین ۱ تا ۳۶۰ باشد.", nameof(installmentCount));

        if (!usePersianMonthlySchedule && intervalDays is < 1 or > 3650)
            throw new ArgumentException("فاصله بین اقساط باید بین ۱ تا ۳۶۵۰ روز باشد.", nameof(intervalDays));

        var normalizedTitle = loanTitle.Trim();
        var normalizedNotes = Clean(notes);
        var normalizedGuarantor = Clean(guarantorName);
        var normalizedCollateral = Clean(collateralDescription);
        var baseDueUtc = EnsureUtc(firstInstallmentDueUtc);
        var isUtcNoonSentinel = baseDueUtc.Hour == 12
            && baseDueUtc.Minute == 0
            && baseDueUtc.Second == 0
            && baseDueUtc.Millisecond == 0;
        var persianCalendar = usePersianMonthlySchedule ? new PersianCalendar() : null;
        var baseLocal = usePersianMonthlySchedule && !isUtcNoonSentinel ? baseDueUtc.ToLocalTime() : default;

        var adminFeeAmount = adminFeePercent > 0m
            ? Math.Round(principalAmount * adminFeePercent / 100m, 0, MidpointRounding.AwayFromZero)
            : 0m;
        var totalRepayable = principalAmount + adminFeeAmount;

        var parentLoan = new ScheduledTask
        {
            Title = normalizedTitle,
            TaskType = ScheduledTaskType.LoanParent,
            CreationSource = TaskCreationSource.UpfrontBatch,
            ParentTaskId = null,
            AssigneePartyId = borrowerPartyId,
            ScheduledAtUtc = baseDueUtc,
            ExpectedAmount = totalRepayable,
            Status = TaskExecutionStatus.Pending,
            Notes = normalizedNotes
        };

        var loanDetail = new Loan
        {
            ScheduledTaskId = parentLoan.Id,
            BorrowerPartyId = borrowerPartyId,
            LoanNumber = GenerateLoanNumber(parentLoan.Id),
            Title = normalizedTitle,
            PrincipalAmount = principalAmount,
            AdminFeePercent = adminFeePercent,
            AdminFeeAmount = adminFeeAmount,
            TotalRepayableAmount = totalRepayable,
            InstallmentCount = installmentCount,
            IntervalDays = intervalDays,
            UsePersianMonthlySchedule = usePersianMonthlySchedule,
            FirstDueDateUtc = baseDueUtc,
            GuarantorName = normalizedGuarantor,
            CollateralDescription = normalizedCollateral,
            Notes = normalizedNotes,
            CreatedAtUtc = DateTime.UtcNow
        };
        parentLoan.LoanDetail = loanDetail;

        var perPrincipal = Math.Floor(principalAmount / installmentCount);
        var remPrincipal = principalAmount - (perPrincipal * installmentCount);
        var perFee = Math.Floor(adminFeeAmount / installmentCount);
        var remFee = adminFeeAmount - (perFee * installmentCount);

        var installments = new List<ScheduledTask>(installmentCount);
        var installmentDetails = new List<LoanInstallment>(installmentCount);

        for (var i = 1; i <= installmentCount; i++)
        {
            var principalPortion = i == installmentCount ? perPrincipal + remPrincipal : perPrincipal;
            var feePortion = i == installmentCount ? perFee + remFee : perFee;
            var installmentAmount = principalPortion + feePortion;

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

            var detail = new LoanInstallment
            {
                ScheduledTaskId = child.Id,
                LoanId = loanDetail.Id,
                InstallmentNumber = i,
                TotalInstallmentsCount = installmentCount,
                ScheduledAmount = installmentAmount,
                PrincipalPortion = principalPortion,
                FeePortion = feePortion,
                LatePenaltyAmount = 0m,
                DueDateUtc = dueUtc,
                Notes = normalizedNotes
            };
            child.InstallmentDetail = detail;

            installments.Add(child);
            installmentDetails.Add(detail);
            parentLoan.ChildTasks.Add(child);
            loanDetail.Installments.Add(detail);
        }

        return (parentLoan, loanDetail, installments, installmentDetails);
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

        Loan? parentLoanRecord = null;
        if (task.ParentTaskId.HasValue)
        {
            var parent = await _unitOfWork.ScheduledTasks.GetByIdAsync(task.ParentTaskId.Value, cancellationToken)
                ?? throw new KeyNotFoundException($"وظیفه والد با شناسه {task.ParentTaskId} یافت نشد.");

            if (parent.Status == TaskExecutionStatus.Cancelled)
                throw new InvalidOperationException("امکان افزودن زیرمجموعه به وظیفه لغوشده وجود ندارد.");

            if (task.TaskType == ScheduledTaskType.LoanInstallment)
            {
                parentLoanRecord = await _unitOfWork.Loans.Query()
                    .FirstOrDefaultAsync(l => l.ScheduledTaskId == task.ParentTaskId.Value, cancellationToken);
            }
        }

        if (task.Id == Guid.Empty)
            task.Id = Guid.NewGuid();

        task.Title = task.Title.Trim();
        task.Notes = Clean(task.Notes);
        task.ScheduledAtUtc = EnsureUtc(task.ScheduledAtUtc);
        task.Status = TaskExecutionStatus.Pending;
        task.CompletedAtUtc = null;

        await SynchronizeSpecializedExtensionOnCreateAsync(task, parentLoanRecord, cancellationToken);

        await _unitOfWork.ScheduledTasks.AddAsync(task, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (task.ParentTaskId.HasValue)
            await _ledger.RefreshParentTaskStatusAsync(task.ParentTaskId.Value, cancellationToken);

        await dbTransaction.CommitAsync(cancellationToken);
        return task;
    }

    public async Task<MembershipFeeBatchResult> CreateMembershipFeesBatchAsync(
        MembershipFeeBatchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var targetIds = (request.TargetPartyIds ?? Array.Empty<Guid>())
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (targetIds.Count == 0)
            throw new ArgumentException("حداقل یک عضو باید برای تعریف حق عضویت انتخاب شود.", nameof(request));

        if (string.IsNullOrWhiteSpace(request.Title))
            throw new ArgumentException("عنوان حق عضویت الزامی است.", nameof(request));

        if (!Enum.IsDefined(request.FeeType))
            throw new ArgumentException("نوع حق عضویت نامعتبر است.", nameof(request));

        if (!Enum.IsDefined(request.CreationSource))
            throw new ArgumentException("منبع ایجاد حق عضویت نامعتبر است.", nameof(request));

        if (request.Amount <= 0m)
            throw new ArgumentException("مبلغ حق عضویت باید بزرگ‌تر از صفر باشد.", nameof(request));

        if (request.PeriodYear is <= 0)
            throw new ArgumentException("سال دوره حق عضویت نامعتبر است.", nameof(request));

        if (request.PeriodMonth is < 1 or > 12)
            throw new ArgumentException("ماه دوره حق عضویت باید بین ۱ تا ۱۲ باشد.", nameof(request));

        var normalizedTitle = request.Title.Trim();
        var normalizedPeriodTitle = Clean(request.PeriodTitle);
        var normalizedNotes = Clean(request.Notes);
        var normalizedDueUtc = EnsureUtc(request.DueDateUtc);

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        var parties = await _unitOfWork.AccountParties.Query()
            .Where(p => targetIds.Contains(p.Id))
            .Select(p => new { p.Id, p.IsActive })
            .ToListAsync(cancellationToken);

        if (parties.Count != targetIds.Count)
            throw new KeyNotFoundException("برخی از اعضای انتخاب‌شده در سیستم یافت نشدند.");

        if (parties.Any(p => !p.IsActive))
            throw new InvalidOperationException("در میان اعضای انتخاب‌شده عضو غیرفعال وجود دارد؛ فقط اعضای فعال مشمول تعریف حق عضویت هستند.");

        var skipIds = new HashSet<Guid>();
        if (request.SkipDuplicatePeriod)
        {
            var existingQuery = _unitOfWork.MembershipFees.Query()
                .AsNoTracking()
                .Include(f => f.ScheduledTask)
                .Where(f => targetIds.Contains(f.MemberPartyId)
                            && f.FeeType == request.FeeType
                            && f.ScheduledTask.Status != TaskExecutionStatus.Cancelled);

            if (request.PeriodYear.HasValue && request.PeriodMonth.HasValue)
            {
                existingQuery = existingQuery.Where(f =>
                    f.PeriodYear == request.PeriodYear.Value
                    && f.PeriodMonth == request.PeriodMonth.Value);
            }
            else if (request.PeriodYear.HasValue)
            {
                existingQuery = existingQuery.Where(f =>
                    f.PeriodYear == request.PeriodYear.Value
                    && f.PeriodMonth == null);
            }
            else if (normalizedPeriodTitle is not null)
            {
                existingQuery = existingQuery.Where(f => f.PeriodTitle == normalizedPeriodTitle);
            }
            else
            {
                var dayStart = normalizedDueUtc.Date;
                var dayEnd = dayStart.AddDays(1);
                existingQuery = existingQuery.Where(f =>
                    f.ScheduledTask.Title == normalizedTitle
                    && f.DueDateUtc >= dayStart
                    && f.DueDateUtc < dayEnd);
            }

            var existingPartyIds = await existingQuery
                .Select(f => f.MemberPartyId)
                .Distinct()
                .ToListAsync(cancellationToken);

            foreach (var id in existingPartyIds)
                skipIds.Add(id);
        }

        var createdTasks = new List<ScheduledTask>(targetIds.Count);
        var createdFees = new List<MembershipFee>(targetIds.Count);

        foreach (var partyId in targetIds)
        {
            if (skipIds.Contains(partyId))
                continue;

            var task = new ScheduledTask
            {
                Title = normalizedTitle,
                TaskType = ScheduledTaskType.MembershipFee,
                CreationSource = request.CreationSource,
                ParentTaskId = null,
                AssigneePartyId = partyId,
                ScheduledAtUtc = normalizedDueUtc,
                ExpectedAmount = request.Amount,
                Status = TaskExecutionStatus.Pending,
                Notes = normalizedNotes
            };

            var fee = new MembershipFee
            {
                ScheduledTaskId = task.Id,
                MemberPartyId = partyId,
                FeeType = request.FeeType,
                PeriodYear = request.PeriodYear,
                PeriodMonth = request.PeriodMonth,
                PeriodTitle = normalizedPeriodTitle,
                Amount = request.Amount,
                DueDateUtc = normalizedDueUtc,
                Notes = normalizedNotes
            };

            task.MembershipFeeDetail = fee;
            createdTasks.Add(task);
            createdFees.Add(fee);
        }

        if (createdTasks.Count > 0)
        {
            await _unitOfWork.ScheduledTasks.AddRangeAsync(createdTasks, cancellationToken);
            await _unitOfWork.MembershipFees.AddRangeAsync(createdFees, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        await dbTransaction.CommitAsync(cancellationToken);
        return new MembershipFeeBatchResult(createdTasks.Count, skipIds.Count, createdTasks);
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

        var stored = await _unitOfWork.ScheduledTasks.Query()
            .Include(t => t.LoanDetail)
            .Include(t => t.InstallmentDetail)
            .Include(t => t.MembershipFeeDetail)
            .FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken)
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

        if (stored.LoanDetail is not null)
        {
            stored.LoanDetail.Title = stored.Title;
            stored.LoanDetail.FirstDueDateUtc = normalizedDueUtc;
            stored.LoanDetail.Notes = stored.Notes;
            if (expectedAmount.HasValue)
            {
                stored.LoanDetail.TotalRepayableAmount = expectedAmount.Value;
                if (stored.LoanDetail.AdminFeeAmount == 0m)
                    stored.LoanDetail.PrincipalAmount = expectedAmount.Value;
            }
            _unitOfWork.Loans.Update(stored.LoanDetail);
        }

        if (stored.InstallmentDetail is not null)
        {
            stored.InstallmentDetail.DueDateUtc = normalizedDueUtc;
            stored.InstallmentDetail.Notes = stored.Notes;
            if (expectedAmount.HasValue)
            {
                stored.InstallmentDetail.ScheduledAmount = expectedAmount.Value;
                if (stored.InstallmentDetail.FeePortion > expectedAmount.Value)
                {
                    stored.InstallmentDetail.FeePortion = 0m;
                    stored.InstallmentDetail.PrincipalPortion = expectedAmount.Value;
                }
                else
                {
                    stored.InstallmentDetail.PrincipalPortion = expectedAmount.Value - stored.InstallmentDetail.FeePortion;
                }
            }
            _unitOfWork.LoanInstallments.Update(stored.InstallmentDetail);
        }

        if (stored.MembershipFeeDetail is not null)
        {
            stored.MembershipFeeDetail.DueDateUtc = normalizedDueUtc;
            stored.MembershipFeeDetail.Amount = expectedAmount ?? 0m;
            stored.MembershipFeeDetail.Notes = stored.Notes;
            _unitOfWork.MembershipFees.Update(stored.MembershipFeeDetail);
        }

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
            .Include(t => t.ChildTasks).ThenInclude(c => c.InstallmentDetail)
            .Include(t => t.LoanDetail)
            .Include(t => t.InstallmentDetail).ThenInclude(i => i!.Loan)
            .Include(t => t.MembershipFeeDetail)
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
            .Include(t => t.LoanDetail)
            .Include(t => t.InstallmentDetail)
            .Include(t => t.MembershipFeeDetail)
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
            .Include(t => t.ChildTasks).ThenInclude(c => c.InstallmentDetail)
            .Include(t => t.LoanDetail)
            .Include(t => t.InstallmentDetail)
            .Include(t => t.MembershipFeeDetail)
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
                {
                    child.Notes = Clean(reason);
                    if (child.InstallmentDetail is not null)
                    {
                        child.InstallmentDetail.Notes = child.Notes;
                        child.InstallmentDetail.PaidAtUtc = null;
                        _unitOfWork.LoanInstallments.Update(child.InstallmentDetail);
                    }
                }
                _unitOfWork.ScheduledTasks.Update(child);
            }
        }

        task.Status = TaskExecutionStatus.Cancelled;
        task.CompletedAtUtc = null;
        if (!string.IsNullOrWhiteSpace(reason))
            task.Notes = Clean(reason);

        if (task.LoanDetail is not null)
        {
            task.LoanDetail.Notes = task.Notes;
            _unitOfWork.Loans.Update(task.LoanDetail);
        }

        if (task.InstallmentDetail is not null)
        {
            task.InstallmentDetail.Notes = task.Notes;
            task.InstallmentDetail.PaidAtUtc = null;
            _unitOfWork.LoanInstallments.Update(task.InstallmentDetail);
        }

        if (task.MembershipFeeDetail is not null)
        {
            task.MembershipFeeDetail.Notes = task.Notes;
            task.MembershipFeeDetail.PaidAtUtc = null;
            _unitOfWork.MembershipFees.Update(task.MembershipFeeDetail);
        }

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

    private static string GenerateLoanNumber(Guid taskId) =>
        $"LN-{DateTime.UtcNow:yyyyMMdd}-{taskId.ToString("N")[..6].ToUpperInvariant()}";

    private async Task SynchronizeSpecializedExtensionOnCreateAsync(
        ScheduledTask task,
        Loan? parentLoanRecord,
        CancellationToken cancellationToken)
    {
        switch (task.TaskType)
        {
            case ScheduledTaskType.LoanParent:
                if (task.LoanDetail is null)
                {
                    var amount = task.ExpectedAmount ?? 0m;
                    task.LoanDetail = new Loan
                    {
                        ScheduledTaskId = task.Id,
                        BorrowerPartyId = task.AssigneePartyId,
                        LoanNumber = GenerateLoanNumber(task.Id),
                        Title = task.Title,
                        PrincipalAmount = amount,
                        AdminFeePercent = 0m,
                        AdminFeeAmount = 0m,
                        TotalRepayableAmount = amount,
                        InstallmentCount = 0,
                        IntervalDays = 30,
                        UsePersianMonthlySchedule = true,
                        FirstDueDateUtc = task.ScheduledAtUtc,
                        Notes = task.Notes,
                        CreatedAtUtc = DateTime.UtcNow
                    };
                }
                else
                {
                    task.LoanDetail.ScheduledTaskId = task.Id;
                    task.LoanDetail.BorrowerPartyId = task.AssigneePartyId;
                    if (string.IsNullOrWhiteSpace(task.LoanDetail.LoanNumber))
                        task.LoanDetail.LoanNumber = GenerateLoanNumber(task.Id);
                    task.LoanDetail.Title = task.Title;
                    task.LoanDetail.FirstDueDateUtc = task.ScheduledAtUtc;
                    task.LoanDetail.Notes = task.Notes;
                }
                break;

            case ScheduledTaskType.LoanInstallment:
                var nextNumber = 1;
                var totalCount = 1;
                if (parentLoanRecord is not null)
                {
                    var existingMax = await _unitOfWork.LoanInstallments.Query()
                        .Where(i => i.LoanId == parentLoanRecord.Id)
                        .Select(i => (int?)i.InstallmentNumber)
                        .MaxAsync(cancellationToken) ?? 0;
                    nextNumber = existingMax + 1;
                    totalCount = Math.Max(parentLoanRecord.InstallmentCount + 1, nextNumber);
                    parentLoanRecord.InstallmentCount = totalCount;
                    _unitOfWork.Loans.Update(parentLoanRecord);
                }

                if (task.InstallmentDetail is null)
                {
                    var amount = task.ExpectedAmount ?? 0m;
                    task.InstallmentDetail = new LoanInstallment
                    {
                        ScheduledTaskId = task.Id,
                        LoanId = parentLoanRecord?.Id,
                        InstallmentNumber = nextNumber,
                        TotalInstallmentsCount = totalCount,
                        ScheduledAmount = amount,
                        PrincipalPortion = amount,
                        FeePortion = 0m,
                        LatePenaltyAmount = 0m,
                        DueDateUtc = task.ScheduledAtUtc,
                        Notes = task.Notes
                    };
                }
                else
                {
                    task.InstallmentDetail.ScheduledTaskId = task.Id;
                    task.InstallmentDetail.LoanId ??= parentLoanRecord?.Id;
                    if (task.InstallmentDetail.InstallmentNumber <= 0)
                        task.InstallmentDetail.InstallmentNumber = nextNumber;
                    if (task.InstallmentDetail.TotalInstallmentsCount <= 0)
                        task.InstallmentDetail.TotalInstallmentsCount = totalCount;
                    task.InstallmentDetail.ScheduledAmount = task.ExpectedAmount ?? task.InstallmentDetail.ScheduledAmount;
                    task.InstallmentDetail.DueDateUtc = task.ScheduledAtUtc;
                    task.InstallmentDetail.Notes = task.Notes;
                }
                break;

            case ScheduledTaskType.MembershipFee:
                if (task.MembershipFeeDetail is null)
                {
                    task.MembershipFeeDetail = new MembershipFee
                    {
                        ScheduledTaskId = task.Id,
                        MemberPartyId = task.AssigneePartyId,
                        FeeType = MembershipFeeType.Monthly,
                        Amount = task.ExpectedAmount ?? 0m,
                        DueDateUtc = task.ScheduledAtUtc,
                        Notes = task.Notes
                    };
                }
                else
                {
                    task.MembershipFeeDetail.ScheduledTaskId = task.Id;
                    task.MembershipFeeDetail.MemberPartyId = task.AssigneePartyId;
                    task.MembershipFeeDetail.Amount = task.ExpectedAmount ?? task.MembershipFeeDetail.Amount;
                    task.MembershipFeeDetail.DueDateUtc = task.ScheduledAtUtc;
                    task.MembershipFeeDetail.Notes = task.Notes;
                }
                break;
        }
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
