using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Accounting.Core.Models;
using Accounting.Core.Models.Filtering;
using Accounting.Core.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Core.Services;

public interface IAccountingQueryService
{
    Task<DashboardSummaryDto> GetDashboardSummaryAsync(CancellationToken cancellationToken = default);

    Task<PagedResult<PartySummaryDto>> QueryPartiesAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PartySummaryDto>> ExportPartiesAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default);

    Task<PagedResult<LoanOrInstallmentDto>> QueryScheduledTasksAsync(
        QueryRequest request,
        ScheduledTaskType? scopeType = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LoanOrInstallmentDto>> ExportScheduledTasksAsync(
        QueryRequest request,
        ScheduledTaskType? scopeType = null,
        CancellationToken cancellationToken = default);

    Task<PagedResult<JournalEntryDto>> QueryJournalEntriesAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<JournalEntryDto>> ExportJournalEntriesAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default);

    Task<PagedResult<VirtualLedgerEntryDto>> QueryVirtualLedgerAsync(
        QueryRequest request,
        Guid? virtualAccountId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VirtualLedgerEntryDto>> ExportVirtualLedgerAsync(
        QueryRequest request,
        Guid? virtualAccountId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TrialBalanceRowDto>> GetTrialBalanceAsync(CancellationToken cancellationToken = default);
}

public sealed class AccountingQueryService : IAccountingQueryService
{
    private static readonly VirtualTransactionType[] TaskSettlingTypes =
    {
        VirtualTransactionType.AllocationFromUnallocated,
        VirtualTransactionType.VirtualTransfer,
        VirtualTransactionType.OutboundFromVirtual
    };

    private readonly IUnitOfWork _unitOfWork;

    public AccountingQueryService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    // ------------------------------------------------------------------
    // Dashboard
    // ------------------------------------------------------------------

    public async Task<DashboardSummaryDto> GetDashboardSummaryAsync(CancellationToken cancellationToken = default)
    {
        var realAccounts = await _unitOfWork.RealAccounts.Query()
            .AsNoTracking()
            .OrderBy(a => a.Title)
            .ToListAsync(cancellationToken);

        var virtualAccounts = await _unitOfWork.VirtualAccounts.Query()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var activeMembersCount = await _unitOfWork.AccountParties.Query()
            .AsNoTracking()
            .CountAsync(p => p.IsActive, cancellationToken);

        var loanTasks = await _unitOfWork.ScheduledTasks.Query()
            .AsNoTracking()
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Individual)
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Organization)
            .Include(t => t.LoanDetail)
            .Include(t => t.InstallmentDetail).ThenInclude(i => i!.Loan)
            .Where(t => t.TaskType == ScheduledTaskType.LoanParent || t.TaskType == ScheduledTaskType.LoanInstallment)
            .OrderBy(t => t.ScheduledAtUtc)
            .ToListAsync(cancellationToken);

        var settlingMovements = await _unitOfWork.VirtualTransactions.Query()
            .AsNoTracking()
            .Where(v => v.ScheduledTaskId != null
                        && v.Status == TransactionStatus.Posted
                        && TaskSettlingTypes.Contains(v.TransactionType))
            .Select(v => new { TaskId = v.ScheduledTaskId!.Value, v.Amount })
            .ToListAsync(cancellationToken);

        var settledLookup = settlingMovements
            .GroupBy(x => x.TaskId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var loanParents = loanTasks
            .Where(t => t.TaskType == ScheduledTaskType.LoanParent && t.Status != TaskExecutionStatus.Cancelled)
            .ToList();

        var installments = loanTasks
            .Where(t => t.TaskType == ScheduledTaskType.LoanInstallment && t.Status != TaskExecutionStatus.Cancelled)
            .ToList();

        var childrenByParent = installments
            .Where(i => i.ParentTaskId.HasValue)
            .GroupBy(i => i.ParentTaskId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        decimal totalLoansRemaining = 0m;
        int activeLoansCount = 0;
        foreach (var loan in loanParents)
        {
            if (loan.Status != TaskExecutionStatus.Completed)
                activeLoansCount++;

            var expected = loan.ExpectedAmount ?? 0m;
            decimal settled = 0m;
            if (childrenByParent.TryGetValue(loan.Id, out var children))
            {
                settled = children.Sum(c => settledLookup.GetValueOrDefault(c.Id, 0m));
            }
            else
            {
                settled = settledLookup.GetValueOrDefault(loan.Id, 0m);
            }

            totalLoansRemaining += Math.Max(0m, expected - settled);
        }

        var nowUtc = DateTime.UtcNow;
        var next7DaysUtc = nowUtc.AddDays(7);

        var overdueInstallments = installments
            .Where(i => i.Status == TaskExecutionStatus.Overdue)
            .ToList();

        var upcomingInstallments = installments
            .Where(i => (i.Status == TaskExecutionStatus.Pending || i.Status == TaskExecutionStatus.InProgress)
                        && i.ScheduledAtUtc <= next7DaysUtc)
            .ToList();

        var urgentDtos = overdueInstallments
            .Concat(upcomingInstallments)
            .DistinctBy(i => i.Id)
            .OrderBy(i => i.ScheduledAtUtc)
            .Take(10)
            .Select((t, idx) => MapTaskDto(t, $"INS-{1001 + idx}", settledLookup, childrenByParent))
            .ToList();

        var localTodayStartUtc = DateTime.SpecifyKind(DateTime.Now.Date, DateTimeKind.Local).ToUniversalTime();
        var localTodayEndUtc = localTodayStartUtc.AddDays(1);

        var todayTx = await _unitOfWork.Transactions.Query()
            .AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Posted
                        && t.OccurredAtUtc >= localTodayStartUtc
                        && t.OccurredAtUtc < localTodayEndUtc)
            .Select(t => new { t.Direction, t.Amount })
            .ToListAsync(cancellationToken);

        var recentJournal = await QueryJournalEntriesAsync(new QueryRequest
        {
            PageNumber = 1,
            PageSize = 8,
            Sort = new SortDescriptor { FieldName = nameof(JournalEntryDto.OccurredAtUtc), Direction = SortDirection.Descending }
        }, cancellationToken);

        var openMembershipFees = await _unitOfWork.ScheduledTasks.Query()
            .AsNoTracking()
            .Where(t => t.TaskType == ScheduledTaskType.MembershipFee
                        && t.Status != TaskExecutionStatus.Completed
                        && t.Status != TaskExecutionStatus.Cancelled)
            .Select(t => new { t.Id, t.Status, t.ExpectedAmount })
            .ToListAsync(cancellationToken);

        var overdueMembershipFeesCount = openMembershipFees.Count(f => f.Status == TaskExecutionStatus.Overdue);
        var pendingMembershipFeesAmount = openMembershipFees.Sum(f =>
            Math.Max(0m, (f.ExpectedAmount ?? 0m) - settledLookup.GetValueOrDefault(f.Id, 0m)));

        return new DashboardSummaryDto
        {
            TotalRealBalance = realAccounts.Where(a => a.IsActive).Sum(a => a.CurrentBalance),
            TotalMemberSavings = virtualAccounts
                .Where(v => v.AccountType == VirtualAccountType.MemberPersonalBalance)
                .Sum(v => v.Balance),
            TotalFundGeneralPool = virtualAccounts
                .Where(v => v.AccountType == VirtualAccountType.FundGeneralPool)
                .Sum(v => v.Balance),
            TotalUnallocatedHolding = virtualAccounts
                .Where(v => v.AccountType == VirtualAccountType.UnallocatedHolding)
                .Sum(v => v.Balance),
            TotalVirtualBalance = virtualAccounts.Sum(v => v.Balance),
            TotalLoansPrincipal = loanParents.Sum(l => l.ExpectedAmount ?? 0m),
            TotalLoansRemaining = totalLoansRemaining,
            ActiveLoansCount = activeLoansCount,
            OverdueInstallmentsCount = overdueInstallments.Count,
            OverdueInstallmentsAmount = overdueInstallments.Sum(i => Math.Max(0m, (i.ExpectedAmount ?? 0m) - settledLookup.GetValueOrDefault(i.Id, 0m))),
            UpcomingInstallmentsCount = upcomingInstallments.Count,
            UpcomingInstallmentsAmount = upcomingInstallments.Sum(i => Math.Max(0m, (i.ExpectedAmount ?? 0m) - settledLookup.GetValueOrDefault(i.Id, 0m))),
            PendingMembershipFeesCount = openMembershipFees.Count,
            OverdueMembershipFeesCount = overdueMembershipFeesCount,
            PendingMembershipFeesAmount = pendingMembershipFeesAmount,
            ActiveMembersCount = activeMembersCount,
            TodayTransactionsCount = todayTx.Count,
            TodayInboundTotal = todayTx.Where(t => t.Direction == TransactionDirection.Inbound).Sum(t => t.Amount),
            TodayOutboundTotal = todayTx.Where(t => t.Direction == TransactionDirection.Outbound).Sum(t => t.Amount),
            RealAccounts = realAccounts,
            VirtualPools = virtualAccounts
                .Where(v => v.OwnerPartyId == null)
                .OrderBy(v => v.AccountType)
                .ToList(),
            UrgentInstallments = urgentDtos,
            RecentTransactions = recentJournal.Items
        };
    }

    // ------------------------------------------------------------------
    // Parties / Members
    // ------------------------------------------------------------------

    public async Task<PagedResult<PartySummaryDto>> QueryPartiesAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default)
    {
        var allFiltered = await BuildPartyQueryAsync(request, cancellationToken);
        return Paginate(allFiltered, request, items => new Dictionary<string, decimal>
        {
            ["TotalSavingsBalance"] = items.Sum(x => x.TotalSavingsBalance),
            ["ActiveLoansRemaining"] = items.Sum(x => x.ActiveLoansRemaining)
        });
    }

    public async Task<IReadOnlyList<PartySummaryDto>> ExportPartiesAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default)
    {
        return await BuildPartyQueryAsync(request, cancellationToken);
    }

    private async Task<List<PartySummaryDto>> BuildPartyQueryAsync(
        QueryRequest request,
        CancellationToken cancellationToken)
    {
        var q = _unitOfWork.AccountParties.Query()
            .AsNoTracking()
            .Include(p => p.Individual)
            .Include(p => p.Organization)
            .Include(p => p.VirtualAccounts)
            .AsQueryable();

        // SQL-side date & status pre-filtering where possible
        foreach (var filter in request.Filters)
        {
            if (filter.FieldName == nameof(PartySummaryDto.CreatedAtUtc))
                q = ApplyDateFilter(q, p => p.CreatedAtUtc, filter);
            else if (filter.FieldName == nameof(PartySummaryDto.MembershipDateUtc))
                q = ApplyDateFilter(q, p => p.MembershipDateUtc, filter);
            else if (filter.FieldName == nameof(PartySummaryDto.IsActive) && filter.BoolValue.HasValue)
                q = q.Where(p => p.IsActive == filter.BoolValue.Value);
        }

        var parties = await q.OrderBy(p => p.CreatedAtUtc).ToListAsync(cancellationToken);

        var loanTasks = await _unitOfWork.ScheduledTasks.Query()
            .AsNoTracking()
            .Where(t => (t.TaskType == ScheduledTaskType.LoanParent || t.TaskType == ScheduledTaskType.LoanInstallment)
                        && t.Status != TaskExecutionStatus.Cancelled)
            .ToListAsync(cancellationToken);

        var settlingMovements = await _unitOfWork.VirtualTransactions.Query()
            .AsNoTracking()
            .Where(v => v.ScheduledTaskId != null
                        && v.Status == TransactionStatus.Posted
                        && TaskSettlingTypes.Contains(v.TransactionType))
            .Select(v => new { TaskId = v.ScheduledTaskId!.Value, v.Amount })
            .ToListAsync(cancellationToken);

        var settledLookup = settlingMovements
            .GroupBy(x => x.TaskId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var childrenByParent = loanTasks
            .Where(t => t.TaskType == ScheduledTaskType.LoanInstallment && t.ParentTaskId.HasValue)
            .GroupBy(t => t.ParentTaskId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<PartySummaryDto>(parties.Count);
        for (int i = 0; i < parties.Count; i++)
        {
            var p = parties[i];
            var displayName = ResolvePartyName(p);
            var natOrTax = p.PartyType == PartyType.Individual ? p.Individual?.NationalId : p.Organization?.TaxId;
            var phone = p.PartyType == PartyType.Individual ? p.Individual?.PhoneNumber : p.Organization?.PhoneNumber;
            var email = p.PartyType == PartyType.Individual ? p.Individual?.Email : p.Organization?.Email;
            var address = p.PartyType == PartyType.Individual ? p.Individual?.Address : p.Organization?.Address;
            var bankCard = p.PartyType == PartyType.Individual
                ? p.Individual?.ExternalBankCardOrIban
                : p.Organization?.ExternalBankCardOrIban;

            var savings = p.VirtualAccounts
                .Where(v => v.AccountType is VirtualAccountType.MemberPersonalBalance or VirtualAccountType.PrepaymentCredit)
                .Sum(v => v.Balance);

            var partyLoans = loanTasks
                .Where(t => t.TaskType == ScheduledTaskType.LoanParent && t.AssigneePartyId == p.Id)
                .ToList();

            decimal loansRemaining = 0m;
            int activeLoans = 0;
            foreach (var loan in partyLoans)
            {
                if (loan.Status != TaskExecutionStatus.Completed)
                    activeLoans++;

                var settled = childrenByParent.TryGetValue(loan.Id, out var children)
                    ? children.Sum(c => settledLookup.GetValueOrDefault(c.Id, 0m))
                    : settledLookup.GetValueOrDefault(loan.Id, 0m);

                loansRemaining += Math.Max(0m, (loan.ExpectedAmount ?? 0m) - settled);
            }

            rows.Add(new PartySummaryDto
            {
                PartyId = p.Id,
                MemberCode = $"M-{1001 + i}",
                DisplayName = displayName,
                PartyType = p.PartyType,
                PartyTypeDisplay = p.PartyType == PartyType.Individual ? "حقیقی" : "حقوقی",
                FirstName = p.Individual?.FirstName,
                LastName = p.Individual?.LastName,
                FatherName = p.Individual?.FatherName,
                LegalName = p.Organization?.LegalName,
                TradeName = p.Organization?.TradeName,
                RegistrationNumber = p.Organization?.RegistrationNumber,
                NationalOrTaxId = natOrTax,
                PhoneNumber = phone,
                Email = email,
                Address = address,
                ExternalBankCardOrIban = bankCard,
                TotalSavingsBalance = savings,
                ActiveLoansRemaining = loansRemaining,
                ActiveLoanCount = activeLoans,
                IsActive = p.IsActive,
                MembershipDateUtc = p.MembershipDateUtc,
                CreatedAtUtc = p.CreatedAtUtc
            });
        }

        IEnumerable<PartySummaryDto> filtered = rows;

        if (!string.IsNullOrWhiteSpace(request.QuickSearch))
        {
            var term = NormalizeDigits(request.QuickSearch.Trim());
            filtered = filtered.Where(r =>
                ContainsInsensitive(r.MemberCode, term) ||
                ContainsInsensitive(r.DisplayName, term) ||
                ContainsInsensitive(r.FatherName, term) ||
                ContainsInsensitive(r.TradeName, term) ||
                ContainsInsensitive(r.RegistrationNumber, term) ||
                ContainsInsensitive(r.NationalOrTaxId, term) ||
                ContainsInsensitive(r.PhoneNumber, term) ||
                ContainsInsensitive(r.Email, term) ||
                ContainsInsensitive(r.Address, term) ||
                ContainsInsensitive(r.ExternalBankCardOrIban, term));
        }

        foreach (var filter in request.Filters)
        {
            filtered = filter.FieldName switch
            {
                nameof(PartySummaryDto.MemberCode) => filtered.Where(r => MatchText(r.MemberCode, filter)),
                nameof(PartySummaryDto.DisplayName) => filtered.Where(r => MatchText(r.DisplayName, filter)),
                nameof(PartySummaryDto.FatherName) => filtered.Where(r => MatchText(r.FatherName, filter)),
                nameof(PartySummaryDto.TradeName) => filtered.Where(r => MatchText(r.TradeName, filter)),
                nameof(PartySummaryDto.RegistrationNumber) => filtered.Where(r => MatchText(r.RegistrationNumber, filter)),
                nameof(PartySummaryDto.NationalOrTaxId) => filtered.Where(r => MatchText(r.NationalOrTaxId, filter)),
                nameof(PartySummaryDto.PhoneNumber) => filtered.Where(r => MatchText(r.PhoneNumber, filter)),
                nameof(PartySummaryDto.Email) => filtered.Where(r => MatchText(r.Email, filter)),
                nameof(PartySummaryDto.Address) => filtered.Where(r => MatchText(r.Address, filter)),
                nameof(PartySummaryDto.ExternalBankCardOrIban) => filtered.Where(r => MatchText(r.ExternalBankCardOrIban, filter)),
                nameof(PartySummaryDto.PartyType) => filtered.Where(r => MatchSelection(r.PartyType.ToString(), filter)),
                nameof(PartySummaryDto.TotalSavingsBalance) => filtered.Where(r => MatchNumeric(r.TotalSavingsBalance, filter)),
                nameof(PartySummaryDto.ActiveLoansRemaining) => filtered.Where(r => MatchNumeric(r.ActiveLoansRemaining, filter)),
                nameof(PartySummaryDto.ActiveLoanCount) => filtered.Where(r => MatchNumeric(r.ActiveLoanCount, filter)),
                nameof(PartySummaryDto.IsActive) => filtered.Where(r => MatchBool(r.IsActive, filter)),
                nameof(PartySummaryDto.MembershipDateUtc) => filtered.Where(r => MatchDate(r.MembershipDateUtc, filter)),
                nameof(PartySummaryDto.CreatedAtUtc) => filtered.Where(r => MatchDate(r.CreatedAtUtc, filter)),
                _ => filtered
            };
        }

        filtered = ApplyPartySort(filtered, request.Sort);
        return filtered.ToList();
    }

    // ------------------------------------------------------------------
    // Loans & Scheduled Tasks
    // ------------------------------------------------------------------

    public async Task<PagedResult<LoanOrInstallmentDto>> QueryScheduledTasksAsync(
        QueryRequest request,
        ScheduledTaskType? scopeType = null,
        CancellationToken cancellationToken = default)
    {
        var allFiltered = await BuildScheduledTaskQueryAsync(request, scopeType, cancellationToken);
        return Paginate(allFiltered, request, items => new Dictionary<string, decimal>
        {
            ["TotalExpectedAmount"] = items.Sum(x => x.ExpectedAmount),
            ["TotalSettledAmount"] = items.Sum(x => x.SettledAmount),
            ["TotalRemainingAmount"] = items.Sum(x => x.RemainingAmount)
        });
    }

    public async Task<IReadOnlyList<LoanOrInstallmentDto>> ExportScheduledTasksAsync(
        QueryRequest request,
        ScheduledTaskType? scopeType = null,
        CancellationToken cancellationToken = default)
    {
        return await BuildScheduledTaskQueryAsync(request, scopeType, cancellationToken);
    }

    private async Task<List<LoanOrInstallmentDto>> BuildScheduledTaskQueryAsync(
        QueryRequest request,
        ScheduledTaskType? scopeType,
        CancellationToken cancellationToken)
    {
        var q = _unitOfWork.ScheduledTasks.Query()
            .AsNoTracking()
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Individual)
            .Include(t => t.AssigneeParty).ThenInclude(p => p.Organization)
            .Include(t => t.ParentTask)
            .Include(t => t.ChildTasks)
            .Include(t => t.LoanDetail)
            .Include(t => t.InstallmentDetail).ThenInclude(i => i!.Loan)
            .Include(t => t.MembershipFeeDetail)
            .AsQueryable();

        if (scopeType.HasValue)
            q = q.Where(t => t.TaskType == scopeType.Value);

        foreach (var filter in request.Filters)
        {
            if (filter.FieldName == nameof(LoanOrInstallmentDto.ScheduledAtUtc))
                q = ApplyDateFilter(q, t => t.ScheduledAtUtc, filter);
        }

        var tasks = await q.OrderBy(t => t.ScheduledAtUtc).ThenBy(t => t.Id).ToListAsync(cancellationToken);

        var taskIds = tasks.Select(t => t.Id).ToHashSet();
        var childIds = tasks.SelectMany(t => t.ChildTasks.Select(c => c.Id)).ToHashSet();
        var allRelevantIds = taskIds.Union(childIds).ToList();

        var settlingMovements = await _unitOfWork.VirtualTransactions.Query()
            .AsNoTracking()
            .Where(v => v.ScheduledTaskId != null
                        && allRelevantIds.Contains(v.ScheduledTaskId.Value)
                        && v.Status == TransactionStatus.Posted
                        && TaskSettlingTypes.Contains(v.TransactionType))
            .Select(v => new { TaskId = v.ScheduledTaskId!.Value, v.Amount })
            .ToListAsync(cancellationToken);

        var settledLookup = settlingMovements
            .GroupBy(x => x.TaskId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var childrenByParent = tasks
            .Where(t => t.ChildTasks.Count > 0)
            .ToDictionary(t => t.Id, t => t.ChildTasks.ToList());

        var rows = new List<LoanOrInstallmentDto>(tasks.Count);
        for (int i = 0; i < tasks.Count; i++)
        {
            var t = tasks[i];
            var prefix = t.TaskType switch
            {
                ScheduledTaskType.LoanParent => "LN",
                ScheduledTaskType.LoanInstallment => "INS",
                ScheduledTaskType.MembershipFee => "MEM",
                ScheduledTaskType.OverpaymentRefund => "REF",
                _ => "TSK"
            };
            rows.Add(MapTaskDto(t, $"{prefix}-{1001 + i}", settledLookup, childrenByParent));
        }

        IEnumerable<LoanOrInstallmentDto> filtered = rows;

        if (!string.IsNullOrWhiteSpace(request.QuickSearch))
        {
            var term = NormalizeDigits(request.QuickSearch.Trim());
            filtered = filtered.Where(r =>
                ContainsInsensitive(r.DocumentCode, term) ||
                ContainsInsensitive(r.LoanNumber, term) ||
                ContainsInsensitive(r.Title, term) ||
                ContainsInsensitive(r.ParentTaskTitle, term) ||
                ContainsInsensitive(r.BorrowerName, term) ||
                ContainsInsensitive(r.BorrowerNationalId, term) ||
                ContainsInsensitive(r.GuarantorName, term) ||
                ContainsInsensitive(r.PeriodTitle, term) ||
                ContainsInsensitive(r.Notes, term));
        }

        foreach (var filter in request.Filters)
        {
            filtered = filter.FieldName switch
            {
                nameof(LoanOrInstallmentDto.DocumentCode) => filtered.Where(r => MatchText(r.DocumentCode, filter)),
                nameof(LoanOrInstallmentDto.LoanNumber) => filtered.Where(r => MatchText(r.LoanNumber, filter)),
                nameof(LoanOrInstallmentDto.Title) => filtered.Where(r => MatchText(r.Title, filter)),
                nameof(LoanOrInstallmentDto.ParentTaskTitle) => filtered.Where(r => MatchText(r.ParentTaskTitle, filter)),
                nameof(LoanOrInstallmentDto.BorrowerName) => filtered.Where(r => MatchText(r.BorrowerName, filter)),
                nameof(LoanOrInstallmentDto.BorrowerNationalId) => filtered.Where(r => MatchText(r.BorrowerNationalId, filter)),
                nameof(LoanOrInstallmentDto.GuarantorName) => filtered.Where(r => MatchText(r.GuarantorName, filter)),
                nameof(LoanOrInstallmentDto.CollateralDescription) => filtered.Where(r => MatchText(r.CollateralDescription, filter)),
                nameof(LoanOrInstallmentDto.PeriodTitle) => filtered.Where(r => MatchText(r.PeriodTitle, filter)),
                nameof(LoanOrInstallmentDto.Notes) => filtered.Where(r => MatchText(r.Notes, filter)),
                nameof(LoanOrInstallmentDto.TaskType) => filtered.Where(r => MatchSelection(r.TaskType.ToString(), filter)),
                nameof(LoanOrInstallmentDto.FeeType) => filtered.Where(r => r.FeeType.HasValue && MatchSelection(r.FeeType.Value.ToString(), filter)),
                nameof(LoanOrInstallmentDto.CreationSource) => filtered.Where(r => MatchSelection(r.CreationSource.ToString(), filter)),
                nameof(LoanOrInstallmentDto.Status) => filtered.Where(r => MatchSelection(r.Status.ToString(), filter)),
                nameof(LoanOrInstallmentDto.ExpectedAmount) => filtered.Where(r => MatchNumeric(r.ExpectedAmount, filter)),
                nameof(LoanOrInstallmentDto.SettledAmount) => filtered.Where(r => MatchNumeric(r.SettledAmount, filter)),
                nameof(LoanOrInstallmentDto.RemainingAmount) => filtered.Where(r => MatchNumeric(r.RemainingAmount, filter)),
                nameof(LoanOrInstallmentDto.PrincipalAmount) => filtered.Where(r => r.PrincipalAmount.HasValue && MatchNumeric(r.PrincipalAmount.Value, filter)),
                nameof(LoanOrInstallmentDto.AdminFeePercent) => filtered.Where(r => r.AdminFeePercent.HasValue && MatchNumeric(r.AdminFeePercent.Value, filter)),
                nameof(LoanOrInstallmentDto.AdminFeeAmount) => filtered.Where(r => r.AdminFeeAmount.HasValue && MatchNumeric(r.AdminFeeAmount.Value, filter)),
                nameof(LoanOrInstallmentDto.InstallmentNumber) => filtered.Where(r => r.InstallmentNumber.HasValue && MatchNumeric(r.InstallmentNumber.Value, filter)),
                nameof(LoanOrInstallmentDto.PeriodYear) => filtered.Where(r => r.PeriodYear.HasValue && MatchNumeric(r.PeriodYear.Value, filter)),
                nameof(LoanOrInstallmentDto.PeriodMonth) => filtered.Where(r => r.PeriodMonth.HasValue && MatchNumeric(r.PeriodMonth.Value, filter)),
                nameof(LoanOrInstallmentDto.ScheduledAtUtc) => filtered.Where(r => MatchDate(r.ScheduledAtUtc, filter)),
                nameof(LoanOrInstallmentDto.CompletedAtUtc) => filtered.Where(r => r.CompletedAtUtc.HasValue && MatchDate(r.CompletedAtUtc.Value, filter)),
                _ => filtered
            };
        }

        filtered = ApplyTaskSort(filtered, request.Sort);
        return filtered.ToList();
    }

    // ------------------------------------------------------------------
    // Real Transactions / Journal Documents
    // ------------------------------------------------------------------

    public async Task<PagedResult<JournalEntryDto>> QueryJournalEntriesAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default)
    {
        var allFiltered = await BuildJournalQueryAsync(request, cancellationToken);
        return Paginate(allFiltered, request, items => new Dictionary<string, decimal>
        {
            ["TotalDebit"] = items.Where(x => x.Status == TransactionStatus.Posted).Sum(x => x.DebitAmount),
            ["TotalCredit"] = items.Where(x => x.Status == TransactionStatus.Posted).Sum(x => x.CreditAmount),
            ["TotalUnallocated"] = items.Where(x => x.Status == TransactionStatus.Posted).Sum(x => x.UnallocatedAmount)
        });
    }

    public async Task<IReadOnlyList<JournalEntryDto>> ExportJournalEntriesAsync(
        QueryRequest request,
        CancellationToken cancellationToken = default)
    {
        return await BuildJournalQueryAsync(request, cancellationToken);
    }

    private async Task<List<JournalEntryDto>> BuildJournalQueryAsync(
        QueryRequest request,
        CancellationToken cancellationToken)
    {
        var q = _unitOfWork.Transactions.Query()
            .AsNoTracking()
            .Include(t => t.SourceParty).ThenInclude(p => p.Individual)
            .Include(t => t.SourceParty).ThenInclude(p => p.Organization)
            .Include(t => t.DestinationParty).ThenInclude(p => p.Individual)
            .Include(t => t.DestinationParty).ThenInclude(p => p.Organization)
            .Include(t => t.SourceRealAccount)
            .Include(t => t.DestinationRealAccount)
            .AsQueryable();

        foreach (var filter in request.Filters)
        {
            if (filter.FieldName == nameof(JournalEntryDto.OccurredAtUtc))
                q = ApplyDateFilter(q, t => t.OccurredAtUtc, filter);
        }

        var transactions = await q.OrderBy(t => t.OccurredAtUtc).ThenBy(t => t.Id).ToListAsync(cancellationToken);

        var allocatedLookup = (await _unitOfWork.VirtualTransactions.Query()
            .AsNoTracking()
            .Where(v => v.RelatedTransactionId != null
                        && v.Status == TransactionStatus.Posted
                        && v.TransactionType == VirtualTransactionType.AllocationFromUnallocated)
            .Select(v => new { TxId = v.RelatedTransactionId!.Value, v.Amount })
            .ToListAsync(cancellationToken))
            .GroupBy(x => x.TxId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var rows = new List<JournalEntryDto>(transactions.Count);
        for (int i = 0; i < transactions.Count; i++)
        {
            var t = transactions[i];
            var unallocated = t.Direction == TransactionDirection.Inbound && t.Status == TransactionStatus.Posted
                ? Math.Max(0m, t.Amount - allocatedLookup.GetValueOrDefault(t.Id, 0m))
                : 0m;

            var realTitle = t.Direction switch
            {
                TransactionDirection.Inbound => t.DestinationRealAccount?.Title ?? "-",
                TransactionDirection.Outbound => t.SourceRealAccount?.Title ?? "-",
                _ => $"{t.SourceRealAccount?.Title ?? "-"} ← {t.DestinationRealAccount?.Title ?? "-"}"
            };

            rows.Add(new JournalEntryDto
            {
                TransactionId = t.Id,
                DocumentCode = $"DOC-{1001 + i}",
                OccurredAtUtc = t.OccurredAtUtc,
                Direction = t.Direction,
                DirectionDisplay = GetDirectionDisplay(t.Direction),
                SourcePartyId = t.SourcePartyId,
                SourcePartyName = ResolvePartyName(t.SourceParty),
                DestinationPartyId = t.DestinationPartyId,
                DestinationPartyName = ResolvePartyName(t.DestinationParty),
                SourceRealAccountId = t.SourceRealAccountId,
                SourceRealAccountTitle = t.SourceRealAccount?.Title,
                DestinationRealAccountId = t.DestinationRealAccountId,
                DestinationRealAccountTitle = t.DestinationRealAccount?.Title,
                RealAccountTitle = realTitle,
                DebitAmount = t.Direction == TransactionDirection.Outbound ? t.Amount : 0m,
                CreditAmount = t.Direction == TransactionDirection.Inbound ? t.Amount : 0m,
                Amount = t.Amount,
                UnallocatedAmount = unallocated,
                PaymentMethod = t.PaymentMethod,
                PaymentMethodText = GetPaymentMethodDisplay(t.PaymentMethod),
                TrackingCode = t.TrackingCode,
                Status = t.Status,
                StatusDisplay = t.Status == TransactionStatus.Posted ? "ثبت‌شده" : "برگشت‌خورده",
                Description = t.Description,
                ReversedTransactionId = t.ReversedTransactionId
            });
        }

        IEnumerable<JournalEntryDto> filtered = rows;

        if (!string.IsNullOrWhiteSpace(request.QuickSearch))
        {
            var term = NormalizeDigits(request.QuickSearch.Trim());
            filtered = filtered.Where(r =>
                ContainsInsensitive(r.DocumentCode, term) ||
                ContainsInsensitive(r.SourcePartyName, term) ||
                ContainsInsensitive(r.DestinationPartyName, term) ||
                ContainsInsensitive(r.RealAccountTitle, term) ||
                ContainsInsensitive(r.TrackingCode, term) ||
                ContainsInsensitive(r.Description, term));
        }

        foreach (var filter in request.Filters)
        {
            filtered = filter.FieldName switch
            {
                nameof(JournalEntryDto.DocumentCode) => filtered.Where(r => MatchText(r.DocumentCode, filter)),
                nameof(JournalEntryDto.SourcePartyName) => filtered.Where(r => MatchText(r.SourcePartyName, filter)),
                nameof(JournalEntryDto.DestinationPartyName) => filtered.Where(r => MatchText(r.DestinationPartyName, filter)),
                nameof(JournalEntryDto.RealAccountTitle) => filtered.Where(r => MatchText(r.RealAccountTitle, filter)),
                nameof(JournalEntryDto.TrackingCode) => filtered.Where(r => MatchText(r.TrackingCode, filter)),
                nameof(JournalEntryDto.Description) => filtered.Where(r => MatchText(r.Description, filter)),
                nameof(JournalEntryDto.Direction) => filtered.Where(r => MatchSelection(r.Direction.ToString(), filter)),
                nameof(JournalEntryDto.Status) => filtered.Where(r => MatchSelection(r.Status.ToString(), filter)),
                nameof(JournalEntryDto.PaymentMethod) => filtered.Where(r => MatchSelection(r.PaymentMethod.ToString(), filter)),
                nameof(JournalEntryDto.Amount) => filtered.Where(r => MatchNumeric(r.Amount, filter)),
                nameof(JournalEntryDto.UnallocatedAmount) => filtered.Where(r => MatchNumeric(r.UnallocatedAmount, filter)),
                nameof(JournalEntryDto.OccurredAtUtc) => filtered.Where(r => MatchDate(r.OccurredAtUtc, filter)),
                _ => filtered
            };
        }

        filtered = ApplyJournalSort(filtered, request.Sort);
        return filtered.ToList();
    }

    // ------------------------------------------------------------------
    // Virtual Ledger
    // ------------------------------------------------------------------

    public async Task<PagedResult<VirtualLedgerEntryDto>> QueryVirtualLedgerAsync(
        QueryRequest request,
        Guid? virtualAccountId = null,
        CancellationToken cancellationToken = default)
    {
        var allFiltered = await BuildVirtualLedgerQueryAsync(request, virtualAccountId, cancellationToken);
        return Paginate(allFiltered, request, items => new Dictionary<string, decimal>
        {
            ["TotalAmount"] = items.Where(x => x.Status == TransactionStatus.Posted).Sum(x => x.Amount)
        });
    }

    public async Task<IReadOnlyList<VirtualLedgerEntryDto>> ExportVirtualLedgerAsync(
        QueryRequest request,
        Guid? virtualAccountId = null,
        CancellationToken cancellationToken = default)
    {
        return await BuildVirtualLedgerQueryAsync(request, virtualAccountId, cancellationToken);
    }

    private async Task<List<VirtualLedgerEntryDto>> BuildVirtualLedgerQueryAsync(
        QueryRequest request,
        Guid? virtualAccountId,
        CancellationToken cancellationToken)
    {
        var q = _unitOfWork.VirtualTransactions.Query()
            .AsNoTracking()
            .Include(v => v.SourceVirtualAccount)
            .Include(v => v.DestinationVirtualAccount)
            .Include(v => v.ScheduledTask)
            .AsQueryable();

        if (virtualAccountId.HasValue)
            q = q.Where(v => v.SourceVirtualAccountId == virtualAccountId.Value
                             || v.DestinationVirtualAccountId == virtualAccountId.Value);

        foreach (var filter in request.Filters)
        {
            if (filter.FieldName == nameof(VirtualLedgerEntryDto.OccurredAtUtc))
                q = ApplyDateFilter(q, v => v.OccurredAtUtc, filter);
        }

        var movements = await q.OrderBy(v => v.OccurredAtUtc).ThenBy(v => v.Id).ToListAsync(cancellationToken);

        var rows = new List<VirtualLedgerEntryDto>(movements.Count);
        for (int i = 0; i < movements.Count; i++)
        {
            var m = movements[i];
            rows.Add(new VirtualLedgerEntryDto
            {
                VirtualTransactionId = m.Id,
                LedgerCode = $"VTX-{1001 + i}",
                OccurredAtUtc = m.OccurredAtUtc,
                TransactionType = m.TransactionType,
                TransactionTypeDisplay = GetVirtualTypeDisplay(m.TransactionType),
                SourceVirtualAccountId = m.SourceVirtualAccountId,
                SourceAccountTitle = m.SourceVirtualAccount?.Title ?? "ورودی بیرونی (سیستم)",
                DestinationVirtualAccountId = m.DestinationVirtualAccountId,
                DestinationAccountTitle = m.DestinationVirtualAccount?.Title ?? "خروجی بیرونی (سیستم)",
                Amount = m.Amount,
                Status = m.Status,
                StatusDisplay = m.Status == TransactionStatus.Posted ? "ثبت‌شده" : "برگشت‌خورده",
                RelatedTransactionId = m.RelatedTransactionId,
                ReversedVirtualTransactionId = m.ReversedVirtualTransactionId,
                ScheduledTaskId = m.ScheduledTaskId,
                ScheduledTaskTitle = m.ScheduledTask?.Title,
                Description = m.Description
            });
        }

        IEnumerable<VirtualLedgerEntryDto> filtered = rows;

        if (!string.IsNullOrWhiteSpace(request.QuickSearch))
        {
            var term = NormalizeDigits(request.QuickSearch.Trim());
            filtered = filtered.Where(r =>
                ContainsInsensitive(r.LedgerCode, term) ||
                ContainsInsensitive(r.SourceAccountTitle, term) ||
                ContainsInsensitive(r.DestinationAccountTitle, term) ||
                ContainsInsensitive(r.ScheduledTaskTitle, term) ||
                ContainsInsensitive(r.Description, term));
        }

        foreach (var filter in request.Filters)
        {
            filtered = filter.FieldName switch
            {
                nameof(VirtualLedgerEntryDto.LedgerCode) => filtered.Where(r => MatchText(r.LedgerCode, filter)),
                nameof(VirtualLedgerEntryDto.SourceAccountTitle) => filtered.Where(r => MatchText(r.SourceAccountTitle, filter)),
                nameof(VirtualLedgerEntryDto.DestinationAccountTitle) => filtered.Where(r => MatchText(r.DestinationAccountTitle, filter)),
                nameof(VirtualLedgerEntryDto.ScheduledTaskTitle) => filtered.Where(r => MatchText(r.ScheduledTaskTitle, filter)),
                nameof(VirtualLedgerEntryDto.Description) => filtered.Where(r => MatchText(r.Description, filter)),
                nameof(VirtualLedgerEntryDto.TransactionType) => filtered.Where(r => MatchSelection(r.TransactionType.ToString(), filter)),
                nameof(VirtualLedgerEntryDto.Status) => filtered.Where(r => MatchSelection(r.Status.ToString(), filter)),
                nameof(VirtualLedgerEntryDto.Amount) => filtered.Where(r => MatchNumeric(r.Amount, filter)),
                nameof(VirtualLedgerEntryDto.OccurredAtUtc) => filtered.Where(r => MatchDate(r.OccurredAtUtc, filter)),
                _ => filtered
            };
        }

        filtered = ApplyVirtualSort(filtered, request.Sort);
        return filtered.ToList();
    }

    // ------------------------------------------------------------------
    // Trial Balance
    // ------------------------------------------------------------------

    public async Task<IReadOnlyList<TrialBalanceRowDto>> GetTrialBalanceAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await _unitOfWork.VirtualAccounts.Query()
            .AsNoTracking()
            .Include(a => a.OwnerParty).ThenInclude(p => p!.Individual)
            .Include(a => a.OwnerParty).ThenInclude(p => p!.Organization)
            .OrderBy(a => a.AccountType)
            .ThenBy(a => a.Title)
            .ToListAsync(cancellationToken);

        var movements = await _unitOfWork.VirtualTransactions.Query()
            .AsNoTracking()
            .Where(v => v.Status == TransactionStatus.Posted)
            .Select(v => new { v.SourceVirtualAccountId, v.DestinationVirtualAccountId, v.Amount })
            .ToListAsync(cancellationToken);

        var debitSums = movements
            .Where(m => m.SourceVirtualAccountId.HasValue)
            .GroupBy(m => m.SourceVirtualAccountId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var creditSums = movements
            .Where(m => m.DestinationVirtualAccountId.HasValue)
            .GroupBy(m => m.DestinationVirtualAccountId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var result = new List<TrialBalanceRowDto>(accounts.Count);
        for (int i = 0; i < accounts.Count; i++)
        {
            var a = accounts[i];
            result.Add(new TrialBalanceRowDto
            {
                AccountCode = $"VA-{101 + i}",
                AccountTitle = a.Title,
                AccountCategory = GetVirtualAccountTypeDisplay(a.AccountType),
                OwnerName = a.OwnerParty != null ? ResolvePartyName(a.OwnerParty) : "صندوق (مشترک)",
                TotalDebit = debitSums.GetValueOrDefault(a.Id, 0m),
                TotalCredit = creditSums.GetValueOrDefault(a.Id, 0m),
                CurrentBalance = a.Balance,
                IsActive = a.IsActive
            });
        }

        return result;
    }

    // ------------------------------------------------------------------
    // Mapping & Helpers
    // ------------------------------------------------------------------

    private static LoanOrInstallmentDto MapTaskDto(
        ScheduledTask t,
        string docCode,
        Dictionary<Guid, decimal> settledLookup,
        Dictionary<Guid, List<ScheduledTask>> childrenByParent)
    {
        var expected = t.ExpectedAmount ?? 0m;
        decimal settled;
        int childCount = 0;
        int completedChildren = 0;

        if (t.TaskType == ScheduledTaskType.LoanParent && childrenByParent.TryGetValue(t.Id, out var children))
        {
            childCount = children.Count;
            completedChildren = children.Count(c => c.Status == TaskExecutionStatus.Completed);
            settled = children.Sum(c => settledLookup.GetValueOrDefault(c.Id, 0m));
        }
        else
        {
            settled = settledLookup.GetValueOrDefault(t.Id, 0m);
        }

        var loan = t.LoanDetail ?? t.InstallmentDetail?.Loan;
        var installment = t.InstallmentDetail;
        var fee = t.MembershipFeeDetail;

        return new LoanOrInstallmentDto
        {
            TaskId = t.Id,
            ParentTaskId = t.ParentTaskId,
            ParentTaskTitle = t.ParentTask?.Title ?? installment?.Loan?.Title,
            DocumentCode = docCode,
            Title = t.Title,
            TaskType = t.TaskType,
            TaskTypeDisplay = GetTaskTypeDisplay(t.TaskType),
            CreationSource = t.CreationSource,
            CreationSourceDisplay = GetCreationSourceDisplay(t.CreationSource),
            AssigneePartyId = t.AssigneePartyId,
            BorrowerName = t.AssigneeParty != null ? ResolvePartyName(t.AssigneeParty) : "-",
            BorrowerNationalId = t.AssigneeParty?.PartyType == PartyType.Individual
                ? t.AssigneeParty.Individual?.NationalId
                : t.AssigneeParty?.Organization?.TaxId,
            ScheduledAtUtc = t.ScheduledAtUtc,
            ExpectedAmount = expected,
            SettledAmount = settled,
            RemainingAmount = Math.Max(0m, expected - settled),
            Status = t.Status,
            StatusDisplay = GetTaskStatusDisplay(t.Status),
            CompletedAtUtc = t.CompletedAtUtc,
            Notes = t.Notes,
            ChildCount = childCount,
            CompletedChildCount = completedChildren,

            LoanId = loan?.Id,
            LoanNumber = loan?.LoanNumber,
            PrincipalAmount = loan?.PrincipalAmount,
            AdminFeePercent = loan?.AdminFeePercent,
            AdminFeeAmount = loan?.AdminFeeAmount,
            TotalRepayableAmount = loan?.TotalRepayableAmount,
            GuarantorName = loan?.GuarantorName,
            CollateralDescription = loan?.CollateralDescription,
            DisbursedAtUtc = loan?.DisbursedAtUtc,

            InstallmentId = installment?.Id,
            InstallmentNumber = installment?.InstallmentNumber,
            TotalInstallmentsCount = installment?.TotalInstallmentsCount,
            PrincipalPortion = installment?.PrincipalPortion,
            FeePortion = installment?.FeePortion,
            LatePenaltyAmount = installment?.LatePenaltyAmount,

            MembershipFeeId = fee?.Id,
            FeeType = fee?.FeeType,
            FeeTypeDisplay = fee != null ? GetMembershipFeeTypeDisplay(fee.FeeType) : null,
            PeriodYear = fee?.PeriodYear,
            PeriodMonth = fee?.PeriodMonth,
            PeriodTitle = fee?.PeriodTitle,

            PaidAtUtc = installment?.PaidAtUtc ?? fee?.PaidAtUtc ?? t.CompletedAtUtc
        };
    }

    private static PagedResult<T> Paginate<T>(
        List<T> allItems,
        QueryRequest request,
        Func<List<T>, Dictionary<string, decimal>> aggregateFactory)
    {
        var pageSize = Math.Clamp(request.PageSize, 5, 500);
        var totalCount = allItems.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        var pageNumber = Math.Clamp(request.PageNumber, 1, totalPages);

        var pagedItems = allItems
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new PagedResult<T>
        {
            Items = pagedItems,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize,
            Aggregates = aggregateFactory(allItems)
        };
    }

    private static IQueryable<TEntity> ApplyDateFilter<TEntity>(
        IQueryable<TEntity> q,
        System.Linq.Expressions.Expression<Func<TEntity, DateTime>> selector,
        ColumnFilter filter)
    {
        // Evaluated cleanly when translating simple date comparisons
        var param = selector.Parameters[0];
        var member = selector.Body;

        if (filter.Operator == FilterOperator.GreaterThanOrEqual && filter.DateFromUtc.HasValue)
        {
            var from = System.Linq.Expressions.Expression.Constant(filter.DateFromUtc.Value);
            var body = System.Linq.Expressions.Expression.GreaterThanOrEqual(member, from);
            return q.Where(System.Linq.Expressions.Expression.Lambda<Func<TEntity, bool>>(body, param));
        }

        if (filter.Operator == FilterOperator.LessThanOrEqual && filter.DateToUtc.HasValue)
        {
            var to = System.Linq.Expressions.Expression.Constant(filter.DateToUtc.Value);
            var body = System.Linq.Expressions.Expression.LessThanOrEqual(member, to);
            return q.Where(System.Linq.Expressions.Expression.Lambda<Func<TEntity, bool>>(body, param));
        }

        if (filter.Operator == FilterOperator.Between && filter.DateFromUtc.HasValue && filter.DateToUtc.HasValue)
        {
            var from = System.Linq.Expressions.Expression.Constant(filter.DateFromUtc.Value);
            var to = System.Linq.Expressions.Expression.Constant(filter.DateToUtc.Value);
            var body = System.Linq.Expressions.Expression.AndAlso(
                System.Linq.Expressions.Expression.GreaterThanOrEqual(member, from),
                System.Linq.Expressions.Expression.LessThanOrEqual(member, to));
            return q.Where(System.Linq.Expressions.Expression.Lambda<Func<TEntity, bool>>(body, param));
        }

        return q;
    }

    private static bool MatchText(string? source, ColumnFilter filter)
    {
        var term = NormalizeDigits(filter.TextValue?.Trim() ?? string.Empty);
        var normalizedSource = NormalizeDigits(source ?? string.Empty);

        return filter.Operator switch
        {
            FilterOperator.Contains => normalizedSource.Contains(term, StringComparison.OrdinalIgnoreCase),
            FilterOperator.Equals => string.Equals(normalizedSource, term, StringComparison.OrdinalIgnoreCase),
            FilterOperator.StartsWith => normalizedSource.StartsWith(term, StringComparison.OrdinalIgnoreCase),
            FilterOperator.EndsWith => normalizedSource.EndsWith(term, StringComparison.OrdinalIgnoreCase),
            FilterOperator.IsEmpty => string.IsNullOrWhiteSpace(source),
            FilterOperator.IsNotEmpty => !string.IsNullOrWhiteSpace(source),
            _ => true
        };
    }

    private static bool MatchNumeric(decimal value, ColumnFilter filter) => filter.Operator switch
    {
        FilterOperator.Equals => filter.NumericFrom.HasValue && value == filter.NumericFrom.Value,
        FilterOperator.GreaterThanOrEqual => !filter.NumericFrom.HasValue || value >= filter.NumericFrom.Value,
        FilterOperator.LessThanOrEqual => !filter.NumericTo.HasValue || value <= filter.NumericTo.Value,
        FilterOperator.Between => (!filter.NumericFrom.HasValue || value >= filter.NumericFrom.Value)
                                  && (!filter.NumericTo.HasValue || value <= filter.NumericTo.Value),
        _ => true
    };

    private static bool MatchDate(DateTime utcValue, ColumnFilter filter) => filter.Operator switch
    {
        FilterOperator.Equals => filter.DateFromUtc.HasValue && utcValue.ToLocalTime().Date == filter.DateFromUtc.Value.ToLocalTime().Date,
        FilterOperator.GreaterThanOrEqual => !filter.DateFromUtc.HasValue || utcValue >= filter.DateFromUtc.Value,
        FilterOperator.LessThanOrEqual => !filter.DateToUtc.HasValue || utcValue <= filter.DateToUtc.Value,
        FilterOperator.Between => (!filter.DateFromUtc.HasValue || utcValue >= filter.DateFromUtc.Value)
                                  && (!filter.DateToUtc.HasValue || utcValue <= filter.DateToUtc.Value),
        _ => true
    };

    private static bool MatchSelection(string value, ColumnFilter filter) =>
        filter.SelectedValues.Count == 0 || filter.SelectedValues.Contains(value, StringComparer.OrdinalIgnoreCase);

    private static bool MatchBool(bool value, ColumnFilter filter) =>
        !filter.BoolValue.HasValue || value == filter.BoolValue.Value;

    private static bool ContainsInsensitive(string? source, string term) =>
        !string.IsNullOrEmpty(source) && NormalizeDigits(source).Contains(term, StringComparison.OrdinalIgnoreCase);

    private static string NormalizeDigits(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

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

    private static IEnumerable<PartySummaryDto> ApplyPartySort(IEnumerable<PartySummaryDto> q, SortDescriptor? sort)
    {
        if (sort is null) return q.OrderBy(x => x.MemberCode);
        var asc = sort.Direction == SortDirection.Ascending;
        return sort.FieldName switch
        {
            nameof(PartySummaryDto.MemberCode) => asc ? q.OrderBy(x => x.MemberCode) : q.OrderByDescending(x => x.MemberCode),
            nameof(PartySummaryDto.DisplayName) => asc ? q.OrderBy(x => x.DisplayName) : q.OrderByDescending(x => x.DisplayName),
            nameof(PartySummaryDto.FatherName) => asc ? q.OrderBy(x => x.FatherName) : q.OrderByDescending(x => x.FatherName),
            nameof(PartySummaryDto.TradeName) => asc ? q.OrderBy(x => x.TradeName) : q.OrderByDescending(x => x.TradeName),
            nameof(PartySummaryDto.RegistrationNumber) => asc ? q.OrderBy(x => x.RegistrationNumber) : q.OrderByDescending(x => x.RegistrationNumber),
            nameof(PartySummaryDto.NationalOrTaxId) => asc ? q.OrderBy(x => x.NationalOrTaxId) : q.OrderByDescending(x => x.NationalOrTaxId),
            nameof(PartySummaryDto.TotalSavingsBalance) => asc ? q.OrderBy(x => x.TotalSavingsBalance) : q.OrderByDescending(x => x.TotalSavingsBalance),
            nameof(PartySummaryDto.ActiveLoansRemaining) => asc ? q.OrderBy(x => x.ActiveLoansRemaining) : q.OrderByDescending(x => x.ActiveLoansRemaining),
            nameof(PartySummaryDto.ActiveLoanCount) => asc ? q.OrderBy(x => x.ActiveLoanCount) : q.OrderByDescending(x => x.ActiveLoanCount),
            nameof(PartySummaryDto.PartyType) => asc ? q.OrderBy(x => x.PartyType) : q.OrderByDescending(x => x.PartyType),
            nameof(PartySummaryDto.IsActive) => asc ? q.OrderBy(x => x.IsActive) : q.OrderByDescending(x => x.IsActive),
            nameof(PartySummaryDto.MembershipDateUtc) => asc ? q.OrderBy(x => x.MembershipDateUtc) : q.OrderByDescending(x => x.MembershipDateUtc),
            _ => asc ? q.OrderBy(x => x.CreatedAtUtc) : q.OrderByDescending(x => x.CreatedAtUtc)
        };
    }

    private static IEnumerable<LoanOrInstallmentDto> ApplyTaskSort(IEnumerable<LoanOrInstallmentDto> q, SortDescriptor? sort)
    {
        if (sort is null) return q.OrderBy(x => x.ScheduledAtUtc);
        var asc = sort.Direction == SortDirection.Ascending;
        return sort.FieldName switch
        {
            nameof(LoanOrInstallmentDto.DocumentCode) => asc ? q.OrderBy(x => x.DocumentCode) : q.OrderByDescending(x => x.DocumentCode),
            nameof(LoanOrInstallmentDto.LoanNumber) => asc ? q.OrderBy(x => x.LoanNumber) : q.OrderByDescending(x => x.LoanNumber),
            nameof(LoanOrInstallmentDto.Title) => asc ? q.OrderBy(x => x.Title) : q.OrderByDescending(x => x.Title),
            nameof(LoanOrInstallmentDto.ParentTaskTitle) => asc ? q.OrderBy(x => x.ParentTaskTitle) : q.OrderByDescending(x => x.ParentTaskTitle),
            nameof(LoanOrInstallmentDto.TaskType) => asc ? q.OrderBy(x => x.TaskType) : q.OrderByDescending(x => x.TaskType),
            nameof(LoanOrInstallmentDto.CreationSource) => asc ? q.OrderBy(x => x.CreationSource) : q.OrderByDescending(x => x.CreationSource),
            nameof(LoanOrInstallmentDto.BorrowerName) => asc ? q.OrderBy(x => x.BorrowerName) : q.OrderByDescending(x => x.BorrowerName),
            nameof(LoanOrInstallmentDto.InstallmentNumber) => asc ? q.OrderBy(x => x.InstallmentNumber) : q.OrderByDescending(x => x.InstallmentNumber),
            nameof(LoanOrInstallmentDto.PrincipalAmount) => asc ? q.OrderBy(x => x.PrincipalAmount) : q.OrderByDescending(x => x.PrincipalAmount),
            nameof(LoanOrInstallmentDto.AdminFeePercent) => asc ? q.OrderBy(x => x.AdminFeePercent) : q.OrderByDescending(x => x.AdminFeePercent),
            nameof(LoanOrInstallmentDto.FeeType) => asc ? q.OrderBy(x => x.FeeType) : q.OrderByDescending(x => x.FeeType),
            nameof(LoanOrInstallmentDto.PeriodYear) => asc ? q.OrderBy(x => x.PeriodYear) : q.OrderByDescending(x => x.PeriodYear),
            nameof(LoanOrInstallmentDto.PeriodMonth) => asc ? q.OrderBy(x => x.PeriodMonth) : q.OrderByDescending(x => x.PeriodMonth),
            nameof(LoanOrInstallmentDto.PeriodTitle) => asc ? q.OrderBy(x => x.PeriodTitle) : q.OrderByDescending(x => x.PeriodTitle),
            nameof(LoanOrInstallmentDto.ExpectedAmount) => asc ? q.OrderBy(x => x.ExpectedAmount) : q.OrderByDescending(x => x.ExpectedAmount),
            nameof(LoanOrInstallmentDto.SettledAmount) => asc ? q.OrderBy(x => x.SettledAmount) : q.OrderByDescending(x => x.SettledAmount),
            nameof(LoanOrInstallmentDto.RemainingAmount) => asc ? q.OrderBy(x => x.RemainingAmount) : q.OrderByDescending(x => x.RemainingAmount),
            nameof(LoanOrInstallmentDto.Status) => asc ? q.OrderBy(x => x.Status) : q.OrderByDescending(x => x.Status),
            nameof(LoanOrInstallmentDto.CompletedAtUtc) => asc ? q.OrderBy(x => x.CompletedAtUtc) : q.OrderByDescending(x => x.CompletedAtUtc),
            _ => asc ? q.OrderBy(x => x.ScheduledAtUtc) : q.OrderByDescending(x => x.ScheduledAtUtc)
        };
    }

    private static IEnumerable<JournalEntryDto> ApplyJournalSort(IEnumerable<JournalEntryDto> q, SortDescriptor? sort)
    {
        if (sort is null) return q.OrderByDescending(x => x.OccurredAtUtc);
        var asc = sort.Direction == SortDirection.Ascending;
        return sort.FieldName switch
        {
            nameof(JournalEntryDto.DocumentCode) => asc ? q.OrderBy(x => x.DocumentCode) : q.OrderByDescending(x => x.DocumentCode),
            nameof(JournalEntryDto.Amount) => asc ? q.OrderBy(x => x.Amount) : q.OrderByDescending(x => x.Amount),
            nameof(JournalEntryDto.DebitAmount) => asc ? q.OrderBy(x => x.DebitAmount) : q.OrderByDescending(x => x.DebitAmount),
            nameof(JournalEntryDto.CreditAmount) => asc ? q.OrderBy(x => x.CreditAmount) : q.OrderByDescending(x => x.CreditAmount),
            nameof(JournalEntryDto.UnallocatedAmount) => asc ? q.OrderBy(x => x.UnallocatedAmount) : q.OrderByDescending(x => x.UnallocatedAmount),
            nameof(JournalEntryDto.SourcePartyName) => asc ? q.OrderBy(x => x.SourcePartyName) : q.OrderByDescending(x => x.SourcePartyName),
            nameof(JournalEntryDto.DestinationPartyName) => asc ? q.OrderBy(x => x.DestinationPartyName) : q.OrderByDescending(x => x.DestinationPartyName),
            nameof(JournalEntryDto.PaymentMethod) => asc ? q.OrderBy(x => x.PaymentMethod) : q.OrderByDescending(x => x.PaymentMethod),
            nameof(JournalEntryDto.TrackingCode) => asc ? q.OrderBy(x => x.TrackingCode) : q.OrderByDescending(x => x.TrackingCode),
            nameof(JournalEntryDto.Status) => asc ? q.OrderBy(x => x.Status) : q.OrderByDescending(x => x.Status),
            _ => asc ? q.OrderBy(x => x.OccurredAtUtc) : q.OrderByDescending(x => x.OccurredAtUtc)
        };
    }

    private static IEnumerable<VirtualLedgerEntryDto> ApplyVirtualSort(IEnumerable<VirtualLedgerEntryDto> q, SortDescriptor? sort)
    {
        if (sort is null) return q.OrderByDescending(x => x.OccurredAtUtc);
        var asc = sort.Direction == SortDirection.Ascending;
        return sort.FieldName switch
        {
            nameof(VirtualLedgerEntryDto.LedgerCode) => asc ? q.OrderBy(x => x.LedgerCode) : q.OrderByDescending(x => x.LedgerCode),
            nameof(VirtualLedgerEntryDto.Amount) => asc ? q.OrderBy(x => x.Amount) : q.OrderByDescending(x => x.Amount),
            nameof(VirtualLedgerEntryDto.SourceAccountTitle) => asc ? q.OrderBy(x => x.SourceAccountTitle) : q.OrderByDescending(x => x.SourceAccountTitle),
            nameof(VirtualLedgerEntryDto.DestinationAccountTitle) => asc ? q.OrderBy(x => x.DestinationAccountTitle) : q.OrderByDescending(x => x.DestinationAccountTitle),
            nameof(VirtualLedgerEntryDto.ScheduledTaskTitle) => asc ? q.OrderBy(x => x.ScheduledTaskTitle) : q.OrderByDescending(x => x.ScheduledTaskTitle),
            nameof(VirtualLedgerEntryDto.TransactionType) => asc ? q.OrderBy(x => x.TransactionType) : q.OrderByDescending(x => x.TransactionType),
            nameof(VirtualLedgerEntryDto.Status) => asc ? q.OrderBy(x => x.Status) : q.OrderByDescending(x => x.Status),
            _ => asc ? q.OrderBy(x => x.OccurredAtUtc) : q.OrderByDescending(x => x.OccurredAtUtc)
        };
    }

    public static string ResolvePartyName(AccountParty party)
    {
        if (party.PartyType == PartyType.Individual && party.Individual != null)
            return $"{party.Individual.FirstName} {party.Individual.LastName}".Trim();

        if (party.PartyType == PartyType.Organization && party.Organization != null)
            return string.IsNullOrWhiteSpace(party.Organization.TradeName)
                ? party.Organization.LegalName
                : $"{party.Organization.LegalName} ({party.Organization.TradeName})";

        return "نامشخص";
    }

    public static string GetTaskTypeDisplay(ScheduledTaskType type) => type switch
    {
        ScheduledTaskType.LoanParent => "پرونده وام",
        ScheduledTaskType.LoanInstallment => "قسط وام",
        ScheduledTaskType.MembershipFee => "حق عضویت",
        ScheduledTaskType.OverpaymentRefund => "بازگشت اضافه‌پرداخت",
        _ => "وظیفه عمومی"
    };

    public static string GetMembershipFeeTypeDisplay(MembershipFeeType type) => type switch
    {
        MembershipFeeType.Monthly => "ماهانه",
        MembershipFeeType.Annual => "سالانه",
        MembershipFeeType.Registration => "ثبت‌نام / ورود",
        MembershipFeeType.SpecialContribution => "مشارکت ویژه",
        _ => type.ToString()
    };

    public static string GetCreationSourceDisplay(TaskCreationSource source) => source switch
    {
        TaskCreationSource.UpfrontBatch => "تولید دسته‌ای اولیه",
        TaskCreationSource.AutoScheduled => "زمان‌بندی خودکار",
        TaskCreationSource.ManualByAdmin => "ثبت دستی مدیر",
        TaskCreationSource.AutoOverpaymentRule => "قانون خودکار اضافه‌پرداخت",
        _ => source.ToString()
    };

    public static string GetTaskStatusDisplay(TaskExecutionStatus status) => status switch
    {
        TaskExecutionStatus.Pending => "در انتظار",
        TaskExecutionStatus.InProgress => "در جریان",
        TaskExecutionStatus.Completed => "تسویه‌شده",
        TaskExecutionStatus.Overdue => "معوق",
        TaskExecutionStatus.Cancelled => "لغوشده",
        _ => status.ToString()
    };

    public static string GetDirectionDisplay(TransactionDirection direction) => direction switch
    {
        TransactionDirection.Inbound => "واریز (ورودی)",
        TransactionDirection.Outbound => "پرداخت / برداشت (خروجی)",
        TransactionDirection.InternalRealTransfer => "انتقال بین حساب‌های صندوق",
        _ => direction.ToString()
    };

    public static string GetPaymentMethodDisplay(PaymentMethodDisplay method) => method switch
    {
        PaymentMethodDisplay.Cash => "نقدی",
        PaymentMethodDisplay.CardToCard => "کارت به کارت",
        PaymentMethodDisplay.BankTransfer => "حواله بانکی",
        PaymentMethodDisplay.PayaOrSatna => "پایا / ساتنا",
        PaymentMethodDisplay.Check => "چک",
        PaymentMethodDisplay.OnlineGateway => "درگاه آنلاین",
        _ => "سایر"
    };

    public static string GetVirtualTypeDisplay(VirtualTransactionType type) => type switch
    {
        VirtualTransactionType.InboundToUnallocated => "ورود به حساب معلق",
        VirtualTransactionType.AllocationFromUnallocated => "تخصیص از حساب معلق",
        VirtualTransactionType.VirtualTransfer => "انتقال دفتری / معین",
        VirtualTransactionType.OutboundFromVirtual => "خروج از حساب مجازی",
        VirtualTransactionType.Reversal => "سند برگشتی",
        _ => type.ToString()
    };

    public static string GetVirtualAccountTypeDisplay(VirtualAccountType type) => type switch
    {
        VirtualAccountType.UnallocatedHolding => "نگهدارنده مبالغ تخصیص‌نیافته",
        VirtualAccountType.MemberPersonalBalance => "پس‌انداز / سپرده عضو",
        VirtualAccountType.FundGeneralPool => "حساب عمومی صندوق",
        VirtualAccountType.MembershipFees => "حق عضویت",
        VirtualAccountType.LoanInstallments => "وصولی اقساط وام",
        VirtualAccountType.OverpaymentRefundHolding => "اضافه‌پرداختی قابل بازگشت",
        VirtualAccountType.PrepaymentCredit => "پیش‌پرداخت / بستانکاری عضو",
        _ => "سایر"
    };
}
