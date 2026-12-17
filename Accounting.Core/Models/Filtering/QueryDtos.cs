using System;
using System.Collections.Generic;

namespace Accounting.Core.Models.Filtering;

public sealed class PartySummaryDto
{
    public Guid PartyId { get; init; }
    public string MemberCode { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public PartyType PartyType { get; init; }
    public string PartyTypeDisplay { get; init; } = string.Empty;
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? FatherName { get; init; }
    public string? LegalName { get; init; }
    public string? TradeName { get; init; }
    public string? RegistrationNumber { get; init; }
    public string? NationalOrTaxId { get; init; }
    public string? PhoneNumber { get; init; }
    public string? Email { get; init; }
    public string? Address { get; init; }
    public string? ExternalBankCardOrIban { get; init; }
    public decimal TotalSavingsBalance { get; init; }
    public decimal ActiveLoansRemaining { get; init; }
    public int ActiveLoanCount { get; init; }
    public bool IsActive { get; init; }
    public DateTime MembershipDateUtc { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}

public sealed class LoanOrInstallmentDto
{
    public Guid TaskId { get; init; }
    public Guid? ParentTaskId { get; init; }
    public string? ParentTaskTitle { get; init; }
    public string DocumentCode { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public ScheduledTaskType TaskType { get; init; }
    public string TaskTypeDisplay { get; init; } = string.Empty;
    public TaskCreationSource CreationSource { get; init; }
    public string CreationSourceDisplay { get; init; } = string.Empty;
    public Guid AssigneePartyId { get; init; }
    public string BorrowerName { get; init; } = string.Empty;
    public string? BorrowerNationalId { get; init; }
    public DateTime ScheduledAtUtc { get; init; }
    public decimal ExpectedAmount { get; init; }
    public decimal SettledAmount { get; init; }
    public decimal RemainingAmount { get; init; }
    public TaskExecutionStatus Status { get; init; }
    public string StatusDisplay { get; init; } = string.Empty;
    public DateTime? CompletedAtUtc { get; init; }
    public string? Notes { get; init; }
    public int ChildCount { get; init; }
    public int CompletedChildCount { get; init; }
    public string ProgressDisplay => ChildCount > 0 ? $"{CompletedChildCount} از {ChildCount}" : "—";

    // Specialized Loan fields (TaskType == LoanParent, or inherited for LoanInstallment)
    public Guid? LoanId { get; init; }
    public string? LoanNumber { get; init; }
    public decimal? PrincipalAmount { get; init; }
    public decimal? AdminFeePercent { get; init; }
    public decimal? AdminFeeAmount { get; init; }
    public decimal? TotalRepayableAmount { get; init; }
    public string? GuarantorName { get; init; }
    public string? CollateralDescription { get; init; }
    public DateTime? DisbursedAtUtc { get; init; }

    // Specialized LoanInstallment fields (TaskType == LoanInstallment)
    public Guid? InstallmentId { get; init; }
    public int? InstallmentNumber { get; init; }
    public int? TotalInstallmentsCount { get; init; }
    public decimal? PrincipalPortion { get; init; }
    public decimal? FeePortion { get; init; }
    public decimal? LatePenaltyAmount { get; init; }
    public string InstallmentSequenceDisplay =>
        InstallmentNumber.HasValue && TotalInstallmentsCount.HasValue
            ? $"{InstallmentNumber} از {TotalInstallmentsCount}"
            : "—";

    // Specialized MembershipFee fields (TaskType == MembershipFee)
    public Guid? MembershipFeeId { get; init; }
    public MembershipFeeType? FeeType { get; init; }
    public string? FeeTypeDisplay { get; init; }
    public int? PeriodYear { get; init; }
    public int? PeriodMonth { get; init; }
    public string? PeriodTitle { get; init; }

    public DateTime? PaidAtUtc { get; init; }
}

public sealed class JournalEntryDto
{
    public Guid TransactionId { get; init; }
    public string DocumentCode { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; }
    public TransactionDirection Direction { get; init; }
    public string DirectionDisplay { get; init; } = string.Empty;
    public Guid SourcePartyId { get; init; }
    public string SourcePartyName { get; init; } = string.Empty;
    public Guid DestinationPartyId { get; init; }
    public string DestinationPartyName { get; init; } = string.Empty;
    public Guid? SourceRealAccountId { get; init; }
    public string? SourceRealAccountTitle { get; init; }
    public Guid? DestinationRealAccountId { get; init; }
    public string? DestinationRealAccountTitle { get; init; }
    public string RealAccountTitle { get; init; } = string.Empty;
    public decimal DebitAmount { get; init; }
    public decimal CreditAmount { get; init; }
    public decimal Amount { get; init; }
    public decimal UnallocatedAmount { get; init; }
    public PaymentMethodDisplay PaymentMethod { get; init; }
    public string PaymentMethodText { get; init; } = string.Empty;
    public string? TrackingCode { get; init; }
    public TransactionStatus Status { get; init; }
    public string StatusDisplay { get; init; } = string.Empty;
    public string? Description { get; init; }
    public Guid? ReversedTransactionId { get; init; }
    public string ReversalStatusDisplay => ReversedTransactionId.HasValue ? "دارای سند برگشتی" : "—";
}

public sealed class VirtualLedgerEntryDto
{
    public Guid VirtualTransactionId { get; init; }
    public string LedgerCode { get; init; } = string.Empty;
    public DateTime OccurredAtUtc { get; init; }
    public VirtualTransactionType TransactionType { get; init; }
    public string TransactionTypeDisplay { get; init; } = string.Empty;
    public Guid? SourceVirtualAccountId { get; init; }
    public string SourceAccountTitle { get; init; } = string.Empty;
    public Guid? DestinationVirtualAccountId { get; init; }
    public string DestinationAccountTitle { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public TransactionStatus Status { get; init; }
    public string StatusDisplay { get; init; } = string.Empty;
    public Guid? RelatedTransactionId { get; init; }
    public string RelatedTransactionDisplay => RelatedTransactionId.HasValue ? "سند واقعی متصل" : "حرکت دفتری";
    public Guid? ReversedVirtualTransactionId { get; init; }
    public string ReversalStatusDisplay => ReversedVirtualTransactionId.HasValue ? "حرکت برگشتی" : "—";
    public Guid? ScheduledTaskId { get; init; }
    public string? ScheduledTaskTitle { get; init; }
    public string? Description { get; init; }
}

public sealed class DashboardSummaryDto
{
    public decimal TotalRealBalance { get; init; }
    public decimal TotalMemberSavings { get; init; }
    public decimal TotalFundGeneralPool { get; init; }
    public decimal TotalUnallocatedHolding { get; init; }
    public decimal TotalVirtualBalance { get; init; }
    public decimal TotalLoansPrincipal { get; init; }
    public decimal TotalLoansRemaining { get; init; }
    public int ActiveLoansCount { get; init; }
    public int OverdueInstallmentsCount { get; init; }
    public decimal OverdueInstallmentsAmount { get; init; }
    public int UpcomingInstallmentsCount { get; init; }
    public decimal UpcomingInstallmentsAmount { get; init; }
    public int PendingMembershipFeesCount { get; init; }
    public int OverdueMembershipFeesCount { get; init; }
    public decimal PendingMembershipFeesAmount { get; init; }
    public int ActiveMembersCount { get; init; }
    public int TodayTransactionsCount { get; init; }
    public decimal TodayInboundTotal { get; init; }
    public decimal TodayOutboundTotal { get; init; }
    public IReadOnlyList<RealAccount> RealAccounts { get; init; } = Array.Empty<RealAccount>();
    public IReadOnlyList<VirtualAccount> VirtualPools { get; init; } = Array.Empty<VirtualAccount>();
    public IReadOnlyList<LoanOrInstallmentDto> UrgentInstallments { get; init; } = Array.Empty<LoanOrInstallmentDto>();
    public IReadOnlyList<JournalEntryDto> RecentTransactions { get; init; } = Array.Empty<JournalEntryDto>();
}

public sealed class TrialBalanceRowDto
{
    public string AccountCode { get; init; } = string.Empty;
    public string AccountTitle { get; init; } = string.Empty;
    public string AccountCategory { get; init; } = string.Empty;
    public string OwnerName { get; init; } = string.Empty;
    public decimal TotalDebit { get; init; }
    public decimal TotalCredit { get; init; }
    public decimal CurrentBalance { get; init; }
    public bool IsActive { get; init; }
}
