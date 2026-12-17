using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Accounting.Core.Models;
using Accounting.Core.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Core.Services;

/// <summary>
/// Application service for real-world transactions. Every operation updates the real account balances,
/// and, where money crosses the system boundary, the matching virtual-ledger movement,
/// all inside one database transaction.
/// </summary>
public interface ITransactionService
{
    /// <summary>
    /// Records money entering a real account. The amount is automatically placed in the
    /// unallocated-holding virtual account until an administrator allocates it.
    /// </summary>
    Task<Transaction> RecordInboundAsync(
        Transaction transaction,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically records money entering a real account and immediately allocates all or part
    /// of it from the unallocated-holding account to <paramref name="destinationVirtualAccountId"/>
    /// (and optionally settles <paramref name="scheduledTaskId"/>) inside one database transaction.
    /// </summary>
    Task<Transaction> RecordInboundAndAllocateAsync(
        Transaction transaction,
        Guid destinationVirtualAccountId,
        decimal? allocationAmount = null,
        Guid? scheduledTaskId = null,
        string? allocationDescription = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically creates a parent loan (<see cref="ScheduledTask"/> + <see cref="Loan"/>) with its scheduled
    /// installments (<see cref="ScheduledTask"/> + <see cref="LoanInstallment"/>) and disburses the principal
    /// from <paramref name="sourceRealAccountId"/> and <paramref name="sourceVirtualAccountId"/>
    /// inside a single database transaction.
    /// </summary>
    Task<(ScheduledTask Loan, Transaction Disbursement)> RecordLoanAndDisburseAsync(
        Guid borrowerPartyId,
        Guid fundPartyId,
        Guid sourceRealAccountId,
        Guid sourceVirtualAccountId,
        string loanTitle,
        decimal principalAmount,
        int installmentCount,
        DateTime firstInstallmentDueUtc,
        int intervalDays = 30,
        bool usePersianMonthlySchedule = false,
        PaymentMethodDisplay paymentMethod = PaymentMethodDisplay.BankTransfer,
        string? trackingCode = null,
        string? notes = null,
        decimal adminFeePercent = 0m,
        string? guarantorName = null,
        string? collateralDescription = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records money leaving a real account. The same amount is debited from
    /// <paramref name="sourceVirtualAccountId"/>, so real and virtual totals stay equal.
    /// </summary>
    Task<Transaction> RecordOutboundAsync(
        Transaction transaction,
        Guid sourceVirtualAccountId,
        Guid? scheduledTaskId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a transfer between two real accounts of the owner. Virtual balances are unaffected.
    /// </summary>
    Task<Transaction> RecordInternalTransferAsync(
        Transaction transaction,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reverses a posted transaction non-destructively: a mirror transaction is posted,
    /// all linked virtual movements are reversed, and the original is marked Reversed.
    /// </summary>
    Task<Transaction> ReverseAsync(
        Guid transactionId,
        string? reason = null,
        CancellationToken cancellationToken = default);

    Task<Transaction?> GetByIdAsync(Guid transactionId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Transaction>> SearchAsync(
        Guid? partyId = null,
        Guid? realAccountId = null,
        TransactionDirection? direction = null,
        TransactionStatus? status = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int skip = 0,
        int take = 100,
        CancellationToken cancellationToken = default);
}

public partial class TransactionService : ITransactionService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly VirtualLedger _ledger;

    public TransactionService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
        _ledger = new VirtualLedger(unitOfWork);
    }

    // ------------------------------------------------------------------
    // Record
    // ------------------------------------------------------------------

    public async Task<Transaction> RecordInboundAsync(
        Transaction transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        transaction.Direction = TransactionDirection.Inbound;

        if (transaction.DestinationRealAccountId is null)
            throw new ArgumentException("حساب واقعی مقصد برای تراکنش ورودی الزامی است.", nameof(transaction));

        if (transaction.SourceRealAccountId is not null)
            throw new ArgumentException("تراکنش ورودی نباید حساب واقعی مبدأ داشته باشد.", nameof(transaction));

        Normalize(transaction);

        await ExecuteInTransactionAsync(async () =>
        {
            await EnsurePartiesAsync(transaction, cancellationToken);
            await ApplyRealBalancesAsync(transaction, requireActiveAccounts: true, cancellationToken);

            await _unitOfWork.Transactions.AddAsync(transaction, cancellationToken);

            var holding = await _ledger.GetOrCreateUnallocatedHoldingAsync(cancellationToken);

            await _ledger.PostAsync(
                VirtualTransactionType.InboundToUnallocated,
                sourceAccountId: null,
                destinationAccountId: holding.Id,
                transaction.Amount,
                transaction.Id,
                scheduledTaskId: null,
                transaction.Description,
                reversedVirtualTransactionId: null,
                cancellationToken);
        }, cancellationToken);

        return transaction;
    }

    public async Task<Transaction> RecordInboundAndAllocateAsync(
        Transaction transaction,
        Guid destinationVirtualAccountId,
        decimal? allocationAmount = null,
        Guid? scheduledTaskId = null,
        string? allocationDescription = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        transaction.Direction = TransactionDirection.Inbound;

        if (transaction.DestinationRealAccountId is null)
            throw new ArgumentException("حساب واقعی مقصد برای تراکنش ورودی الزامی است.", nameof(transaction));
        if (transaction.SourceRealAccountId is not null)
            throw new ArgumentException("تراکنش ورودی نباید حساب واقعی مبدأ داشته باشد.", nameof(transaction));

        Normalize(transaction);

        var allocAmount = allocationAmount ?? transaction.Amount;
        if (allocAmount <= 0m)
            throw new ArgumentException("مبلغ تخصیص باید بزرگ‌تر از صفر باشد.", nameof(allocationAmount));
        if (allocAmount > transaction.Amount)
            throw new InvalidOperationException($"مبلغ تخصیص ({allocAmount:N0}) نمی‌تواند از مبلغ واریز ({transaction.Amount:N0}) بیشتر باشد.");

        await ExecuteInTransactionAsync(async () =>
        {
            await EnsurePartiesAsync(transaction, cancellationToken);
            await ApplyRealBalancesAsync(transaction, requireActiveAccounts: true, cancellationToken);

            await _unitOfWork.Transactions.AddAsync(transaction, cancellationToken);

            var holding = await _ledger.GetOrCreateUnallocatedHoldingAsync(cancellationToken);

            await _ledger.PostAsync(
                VirtualTransactionType.InboundToUnallocated,
                sourceAccountId: null,
                destinationAccountId: holding.Id,
                transaction.Amount,
                transaction.Id,
                scheduledTaskId: null,
                transaction.Description,
                reversedVirtualTransactionId: null,
                cancellationToken);

            await _ledger.PostAsync(
                VirtualTransactionType.AllocationFromUnallocated,
                sourceAccountId: holding.Id,
                destinationAccountId: destinationVirtualAccountId,
                allocAmount,
                transaction.Id,
                scheduledTaskId,
                string.IsNullOrWhiteSpace(allocationDescription) ? transaction.Description : allocationDescription.Trim(),
                reversedVirtualTransactionId: null,
                cancellationToken);
        }, cancellationToken);

        return transaction;
    }

    public async Task<(ScheduledTask Loan, Transaction Disbursement)> RecordLoanAndDisburseAsync(
        Guid borrowerPartyId,
        Guid fundPartyId,
        Guid sourceRealAccountId,
        Guid sourceVirtualAccountId,
        string loanTitle,
        decimal principalAmount,
        int installmentCount,
        DateTime firstInstallmentDueUtc,
        int intervalDays = 30,
        bool usePersianMonthlySchedule = false,
        PaymentMethodDisplay paymentMethod = PaymentMethodDisplay.BankTransfer,
        string? trackingCode = null,
        string? notes = null,
        decimal adminFeePercent = 0m,
        string? guarantorName = null,
        string? collateralDescription = null,
        CancellationToken cancellationToken = default)
    {
        var (parentLoan, loanDetail, installments, installmentDetails) = ScheduledTaskService.BuildLoanGraph(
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

        var disbursement = new Transaction
        {
            Amount = principalAmount,
            Direction = TransactionDirection.Outbound,
            SourcePartyId = fundPartyId,
            DestinationPartyId = borrowerPartyId,
            SourceRealAccountId = sourceRealAccountId,
            PaymentMethod = paymentMethod,
            TrackingCode = trackingCode,
            Description = $"پرداخت اصل {parentLoan.Title}",
            OccurredAtUtc = DateTime.UtcNow
        };
        Normalize(disbursement);

        loanDetail.DisbursementTransactionId = disbursement.Id;
        loanDetail.SourceVirtualAccountId = sourceVirtualAccountId;
        loanDetail.DisbursedAtUtc = disbursement.OccurredAtUtc;

        await ExecuteInTransactionAsync(async () =>
        {
            await EnsurePartiesAsync(disbursement, cancellationToken);
            await ApplyRealBalancesAsync(disbursement, requireActiveAccounts: true, cancellationToken);

            await _unitOfWork.ScheduledTasks.AddAsync(parentLoan, cancellationToken);
            await _unitOfWork.ScheduledTasks.AddRangeAsync(installments, cancellationToken);
            await _unitOfWork.Transactions.AddAsync(disbursement, cancellationToken);
            await _unitOfWork.Loans.AddAsync(loanDetail, cancellationToken);
            await _unitOfWork.LoanInstallments.AddRangeAsync(installmentDetails, cancellationToken);

            await _ledger.PostAsync(
                VirtualTransactionType.OutboundFromVirtual,
                sourceAccountId: sourceVirtualAccountId,
                destinationAccountId: null,
                disbursement.Amount,
                disbursement.Id,
                scheduledTaskId: null,
                disbursement.Description,
                reversedVirtualTransactionId: null,
                cancellationToken);
        }, cancellationToken);

        return (parentLoan, disbursement);
    }

    public async Task<Transaction> RecordOutboundAsync(
        Transaction transaction,
        Guid sourceVirtualAccountId,
        Guid? scheduledTaskId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        transaction.Direction = TransactionDirection.Outbound;

        if (transaction.SourceRealAccountId is null)
            throw new ArgumentException("حساب واقعی مبدأ برای تراکنش خروجی الزامی است.", nameof(transaction));

        if (transaction.DestinationRealAccountId is not null)
            throw new ArgumentException("تراکنش خروجی نباید حساب واقعی مقصد داشته باشد.", nameof(transaction));

        Normalize(transaction);

        await ExecuteInTransactionAsync(async () =>
        {
            await EnsurePartiesAsync(transaction, cancellationToken);
            await ApplyRealBalancesAsync(transaction, requireActiveAccounts: true, cancellationToken);

            await _unitOfWork.Transactions.AddAsync(transaction, cancellationToken);

            await _ledger.PostAsync(
                VirtualTransactionType.OutboundFromVirtual,
                sourceAccountId: sourceVirtualAccountId,
                destinationAccountId: null,
                transaction.Amount,
                transaction.Id,
                scheduledTaskId,
                transaction.Description,
                reversedVirtualTransactionId: null,
                cancellationToken);
        }, cancellationToken);

        return transaction;
    }

    public async Task<Transaction> RecordInternalTransferAsync(
        Transaction transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        transaction.Direction = TransactionDirection.InternalRealTransfer;

        if (transaction.SourceRealAccountId is null || transaction.DestinationRealAccountId is null)
            throw new ArgumentException("انتقال داخلی به حساب واقعی مبدأ و مقصد نیاز دارد.", nameof(transaction));

        if (transaction.SourceRealAccountId == transaction.DestinationRealAccountId)
            throw new ArgumentException("حساب مبدأ و مقصد انتقال داخلی نمی‌توانند یکی باشند.", nameof(transaction));

        Normalize(transaction);

        await ExecuteInTransactionAsync(async () =>
        {
            await EnsurePartiesAsync(transaction, cancellationToken);
            await ApplyRealBalancesAsync(transaction, requireActiveAccounts: true, cancellationToken);

            await _unitOfWork.Transactions.AddAsync(transaction, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        return transaction;
    }

    // ------------------------------------------------------------------
    // Reverse
    // ------------------------------------------------------------------

    public async Task<Transaction> ReverseAsync(
        Guid transactionId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        Transaction? reversal = null;

        await ExecuteInTransactionAsync(async () =>
        {
            var original = await _unitOfWork.Transactions.GetByIdAsync(transactionId, cancellationToken)
                ?? throw new KeyNotFoundException($"تراکنش با شناسه {transactionId} یافت نشد.");

            if (original.Status != TransactionStatus.Posted)
                throw new InvalidOperationException("این تراکنش قبلاً برگشت خورده است.");

            if (original.ReversedTransactionId.HasValue)
                throw new InvalidOperationException("تراکنش برگشتی را نمی‌توان دوباره برگشت زد.");

            // Mirror transaction: opposite direction, parties and real accounts swapped.
            reversal = new Transaction
            {
                Amount = original.Amount,
                Direction = original.Direction switch
                {
                    TransactionDirection.Inbound => TransactionDirection.Outbound,
                    TransactionDirection.Outbound => TransactionDirection.Inbound,
                    _ => TransactionDirection.InternalRealTransfer
                },
                SourcePartyId = original.DestinationPartyId,
                DestinationPartyId = original.SourcePartyId,
                SourceRealAccountId = original.DestinationRealAccountId,
                DestinationRealAccountId = original.SourceRealAccountId,
                PaymentMethod = original.PaymentMethod,
                OccurredAtUtc = DateTime.UtcNow,
                Status = TransactionStatus.Posted,
                ReversedTransactionId = original.Id,
                Description = string.IsNullOrWhiteSpace(reason) ? $"برگشت تراکنش {original.Id}" : reason.Trim()
            };

            await _unitOfWork.Transactions.AddAsync(reversal, cancellationToken);

            // Virtual side first, newest movements first, so that allocations are undone before the inbound placement.
            // A failure here (e.g., the money was already spent from the target account) aborts the whole reversal.
            var movements = await _unitOfWork.VirtualTransactions.Query()
                .Where(v => v.RelatedTransactionId == original.Id
                            && v.Status == TransactionStatus.Posted
                            && v.TransactionType != VirtualTransactionType.Reversal)
                .OrderByDescending(v => v.OccurredAtUtc)
                .ThenByDescending(v => v.TransactionType)
                .ToListAsync(cancellationToken);

            foreach (var movement in movements)
            {
                await _ledger.ReverseAsync(
                    movement,
                    relatedTransactionId: reversal.Id,
                    description: $"برگشت تراکنش {original.Id}",
                    cancellationToken);
            }

            await ApplyRealBalancesAsync(reversal, requireActiveAccounts: false, cancellationToken);

            original.Status = TransactionStatus.Reversed;
            _unitOfWork.Transactions.Update(original);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        return reversal!;
    }

    private async Task ExecuteInTransactionAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);
        try
        {
            await action();
            await dbTransaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await dbTransaction.RollbackAsync(CancellationToken.None);
            _unitOfWork.ClearChangeTracker();
            throw;
        }
    }
}
