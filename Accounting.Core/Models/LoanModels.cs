using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Accounting.Core.Models;

/// <summary>
/// Specialized domain entity for a loan obligation (<see cref="ScheduledTaskType.LoanParent"/>),
/// connected 1-to-0..1 with <see cref="ScheduledTask"/> and 1-to-N with <see cref="LoanInstallment"/>.
/// </summary>
[Table("Loans")]
public class Loan
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// One-to-one foreign key to the underlying parent <see cref="ScheduledTask"/>.
    /// </summary>
    [Required]
    public Guid ScheduledTaskId { get; set; }

    [Required]
    [ForeignKey(nameof(ScheduledTaskId))]
    public ScheduledTask ScheduledTask { get; set; } = null!;

    /// <summary>
    /// Party receiving and repaying this loan.
    /// </summary>
    [Required]
    public Guid BorrowerPartyId { get; set; }

    [Required]
    [ForeignKey(nameof(BorrowerPartyId))]
    public AccountParty BorrowerParty { get; set; } = null!;

    /// <summary>
    /// Optional outbound real transaction that disbursed the loan principal.
    /// </summary>
    public Guid? DisbursementTransactionId { get; set; }

    [ForeignKey(nameof(DisbursementTransactionId))]
    public Transaction? DisbursementTransaction { get; set; }

    /// <summary>
    /// Optional virtual account/pool from which the loan was funded.
    /// </summary>
    public Guid? SourceVirtualAccountId { get; set; }

    [ForeignKey(nameof(SourceVirtualAccountId))]
    public VirtualAccount? SourceVirtualAccount { get; set; }

    [Required]
    [MaxLength(50)]
    public string LoanNumber { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal PrincipalAmount { get; set; }

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal AdminFeePercent { get; set; }

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal AdminFeeAmount { get; set; }

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal TotalRepayableAmount { get; set; }

    [Required]
    public int InstallmentCount { get; set; }

    [Required]
    public int IntervalDays { get; set; } = 30;

    public bool UsePersianMonthlySchedule { get; set; } = true;

    public DateTime? DisbursedAtUtc { get; set; }

    [Required]
    public DateTime FirstDueDateUtc { get; set; }

    [MaxLength(150)]
    public string? GuarantorName { get; set; }

    [MaxLength(300)]
    public string? CollateralDescription { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }

    [Required]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Child installments belonging to this loan (1-to-N relationship).
    /// </summary>
    [InverseProperty(nameof(LoanInstallment.Loan))]
    public ICollection<LoanInstallment> Installments { get; set; } = new List<LoanInstallment>();
}

/// <summary>
/// Specialized domain entity for an installment obligation (<see cref="ScheduledTaskType.LoanInstallment"/>),
/// connected 1-to-0..1 with <see cref="ScheduledTask"/> and N-to-1 with <see cref="Loan"/>.
/// </summary>
[Table("LoanInstallments")]
public class LoanInstallment
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// One-to-one foreign key to the underlying installment <see cref="ScheduledTask"/>.
    /// </summary>
    [Required]
    public Guid ScheduledTaskId { get; set; }

    [Required]
    [ForeignKey(nameof(ScheduledTaskId))]
    public ScheduledTask ScheduledTask { get; set; } = null!;

    /// <summary>
    /// Foreign key to the parent <see cref="Loan"/> (optional only for standalone manual installments).
    /// </summary>
    public Guid? LoanId { get; set; }

    [ForeignKey(nameof(LoanId))]
    public Loan? Loan { get; set; }

    [Required]
    public int InstallmentNumber { get; set; } = 1;

    [Required]
    public int TotalInstallmentsCount { get; set; } = 1;

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal ScheduledAmount { get; set; }

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal PrincipalPortion { get; set; }

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal FeePortion { get; set; }

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal LatePenaltyAmount { get; set; }

    [Required]
    public DateTime DueDateUtc { get; set; }

    public DateTime? PaidAtUtc { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }
}

/// <summary>
/// Specialized domain entity for a membership fee obligation (<see cref="ScheduledTaskType.MembershipFee"/>),
/// connected 1-to-0..1 with <see cref="ScheduledTask"/> and N-to-1 with <see cref="AccountParty"/>.
/// </summary>
[Table("MembershipFees")]
public class MembershipFee
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// One-to-one foreign key to the underlying membership-fee <see cref="ScheduledTask"/>.
    /// </summary>
    [Required]
    public Guid ScheduledTaskId { get; set; }

    [Required]
    [ForeignKey(nameof(ScheduledTaskId))]
    public ScheduledTask ScheduledTask { get; set; } = null!;

    /// <summary>
    /// Member party responsible for this fee.
    /// </summary>
    [Required]
    public Guid MemberPartyId { get; set; }

    [Required]
    [ForeignKey(nameof(MemberPartyId))]
    public AccountParty MemberParty { get; set; } = null!;

    [Required]
    public MembershipFeeType FeeType { get; set; } = MembershipFeeType.Monthly;

    public int? PeriodYear { get; set; }

    public int? PeriodMonth { get; set; }

    [MaxLength(100)]
    public string? PeriodTitle { get; set; }

    [Required]
    [Column(TypeName = "TEXT")]
    public decimal Amount { get; set; }

    [Required]
    public DateTime DueDateUtc { get; set; }

    public DateTime? PaidAtUtc { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }
}
