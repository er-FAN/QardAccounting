using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Accounting.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Core.Services;

public partial class TransactionService
{
    // ------------------------------------------------------------------
    // Query
    // ------------------------------------------------------------------
    public async Task<Transaction?> GetByIdAsync(Guid transactionId, CancellationToken cancellationToken = default)
    {
        return await WithDetails(_unitOfWork.Transactions.Query())
            .FirstOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
    }

    public async Task<IReadOnlyList<Transaction>> SearchAsync(
        Guid? partyId = null,
        Guid? realAccountId = null,
        TransactionDirection? direction = null,
        TransactionStatus? status = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int skip = 0,
        int take = 100,
        CancellationToken cancellationToken = default)
    {
        var q = WithDetails(_unitOfWork.Transactions.Query().AsNoTracking());

        if (partyId.HasValue)
            q = q.Where(t => t.SourcePartyId == partyId.Value || t.DestinationPartyId == partyId.Value);

        if (realAccountId.HasValue)
            q = q.Where(t => t.SourceRealAccountId == realAccountId.Value
                             || t.DestinationRealAccountId == realAccountId.Value);

        if (direction.HasValue)
            q = q.Where(t => t.Direction == direction.Value);

        if (status.HasValue)
            q = q.Where(t => t.Status == status.Value);

        if (fromUtc.HasValue)
            q = q.Where(t => t.OccurredAtUtc >= EnsureUtc(fromUtc.Value));

        if (toUtc.HasValue)
            q = q.Where(t => t.OccurredAtUtc <= EnsureUtc(toUtc.Value));

        return await q
            .OrderByDescending(t => t.OccurredAtUtc)
            .Skip(Math.Max(0, skip))
            .Take(Math.Clamp(take, 1, 1000))
            .ToListAsync(cancellationToken);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static IQueryable<Transaction> WithDetails(IQueryable<Transaction> query) =>
        query
            .Include(t => t.SourceParty).ThenInclude(p => p.Individual)
            .Include(t => t.SourceParty).ThenInclude(p => p.Organization)
            .Include(t => t.DestinationParty).ThenInclude(p => p.Individual)
            .Include(t => t.DestinationParty).ThenInclude(p => p.Organization)
            .Include(t => t.SourceRealAccount)
            .Include(t => t.DestinationRealAccount);

    /// <summary>
    /// Validates and normalizes fields shared by every transaction kind.
    /// Status and identity are always controlled by the service, never by the caller.
    /// </summary>
    private static void Normalize(Transaction transaction)
    {
        if (transaction.Amount <= 0m)
            throw new ArgumentException("مبلغ تراکنش باید بزرگ‌تر از صفر باشد.", nameof(transaction));

        if (!Enum.IsDefined(transaction.PaymentMethod))
            throw new ArgumentException("روش پرداخت نامعتبر است.", nameof(transaction));

        if (transaction.ReversedTransactionId.HasValue)
            throw new ArgumentException("تراکنش برگشتی فقط از طریق ReverseAsync ساخته می‌شود.", nameof(transaction));

        if (transaction.Id == Guid.Empty)
            transaction.Id = Guid.NewGuid();

        transaction.Status = TransactionStatus.Posted;
        transaction.TrackingCode = Clean(transaction.TrackingCode);
        transaction.Description = Clean(transaction.Description);
        transaction.OccurredAtUtc = EnsureUtc(transaction.OccurredAtUtc);
    }

    /// <summary>
    /// Both parties must exist and be active. Inbound/outbound need two different parties;
    /// an internal transfer happens inside one owner party, so both sides must be the same.
    /// </summary>
    private async Task EnsurePartiesAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        var isInternal = transaction.Direction == TransactionDirection.InternalRealTransfer;

        if (isInternal && transaction.SourcePartyId != transaction.DestinationPartyId)
            throw new ArgumentException("در انتقال داخلی، طرف حساب مبدأ و مقصد باید یکی باشد.");

        if (!isInternal && transaction.SourcePartyId == transaction.DestinationPartyId)
            throw new ArgumentException("طرف حساب مبدأ و مقصد نمی‌توانند یکی باشند.");

        await EnsurePartyIsActiveAsync(transaction.SourcePartyId, cancellationToken);

        if (transaction.DestinationPartyId != transaction.SourcePartyId)
            await EnsurePartyIsActiveAsync(transaction.DestinationPartyId, cancellationToken);
    }

    private async Task EnsurePartyIsActiveAsync(Guid partyId, CancellationToken cancellationToken)
    {
        var party = await _unitOfWork.AccountParties.GetByIdAsync(partyId, cancellationToken)
            ?? throw new KeyNotFoundException($"طرف حساب با شناسه {partyId} یافت نشد.");

        if (!party.IsActive)
            throw new InvalidOperationException("طرف حساب غیرفعال است.");
    }

    /// <summary>
    /// Debits the source real account (never below zero) and credits the destination real account.
    /// </summary>
    private async Task ApplyRealBalancesAsync(
        Transaction transaction,
        bool requireActiveAccounts,
        CancellationToken cancellationToken)
    {
        if (transaction.SourceRealAccountId.HasValue)
        {
            var source = await LoadRealAccountAsync(transaction.SourceRealAccountId.Value, requireActiveAccounts, cancellationToken);

            if (source.CurrentBalance < transaction.Amount)
                throw new InvalidOperationException(
                    $"موجودی حساب واقعی «{source.Title}» ({source.CurrentBalance:N0}) برای این مبلغ کافی نیست.");

            source.CurrentBalance -= transaction.Amount;
            _unitOfWork.RealAccounts.Update(source);
        }

        if (transaction.DestinationRealAccountId.HasValue)
        {
            var destination = await LoadRealAccountAsync(transaction.DestinationRealAccountId.Value, requireActiveAccounts, cancellationToken);

            destination.CurrentBalance += transaction.Amount;
            _unitOfWork.RealAccounts.Update(destination);
        }
    }

    private async Task<RealAccount> LoadRealAccountAsync(Guid accountId, bool requireActive, CancellationToken cancellationToken)
    {
        var account = await _unitOfWork.RealAccounts.GetByIdAsync(accountId, cancellationToken)
            ?? throw new KeyNotFoundException($"حساب واقعی با شناسه {accountId} یافت نشد.");

        if (requireActive && !account.IsActive)
            throw new InvalidOperationException($"حساب واقعی «{account.Title}» غیرفعال است.");

        return account;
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