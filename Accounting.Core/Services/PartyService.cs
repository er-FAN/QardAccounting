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
/// Application service for managing counterparties (individuals and organizations).
/// </summary>
public interface IPartyService
{
    /// <summary>
    /// Creates a new individual party from the supplied profile.
    /// The profile is normalized (trimmed, blanks become null) and then persisted as-is.
    /// </summary>
    Task<AccountParty> CreateIndividualAsync(
        IndividualProfile profile,
        DateTime? membershipDateUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new organization party from the supplied profile.
    /// The profile is normalized (trimmed, blanks become null) and then persisted as-is.
    /// </summary>
    Task<AccountParty> CreateOrganizationAsync(
        OrganizationProfile profile,
        DateTime? membershipDateUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the individual profile of an existing party with the values from <paramref name="profile"/>.
    /// Only the editable fields are copied; Id and CreatedAtUtc of the stored profile are preserved.
    /// </summary>
    Task<AccountParty> UpdateIndividualAsync(
        Guid partyId,
        IndividualProfile profile,
        DateTime? membershipDateUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the organization profile of an existing party with the values from <paramref name="profile"/>.
    /// Only the editable fields are copied; Id and CreatedAtUtc of the stored profile are preserved.
    /// </summary>
    Task<AccountParty> UpdateOrganizationAsync(
        Guid partyId,
        OrganizationProfile profile,
        DateTime? membershipDateUtc = null,
        CancellationToken cancellationToken = default);

    Task<AccountParty?> GetByIdAsync(Guid partyId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AccountParty>> SearchAsync(
        string? query = null,
        PartyType? partyType = null,
        bool? isActive = true,
        CancellationToken cancellationToken = default);

    Task SetActiveStatusAsync(Guid partyId, bool isActive, CancellationToken cancellationToken = default);
}

public class PartyService : IPartyService
{
    private readonly IUnitOfWork _unitOfWork;

    public PartyService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    // ------------------------------------------------------------------
    // Create
    // ------------------------------------------------------------------

    public async Task<AccountParty> CreateIndividualAsync(
        IndividualProfile profile,
        DateTime? membershipDateUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        NormalizeIndividual(profile);

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);
        await EnsureNationalIdUniqueAsync(profile.NationalId, excludedProfileId: null, cancellationToken);

        // The party links to the profile through both the navigation property and the FK,
        // so the relationship is consistent even before the first SaveChanges.
        var party = new AccountParty
        {
            PartyType = PartyType.Individual,
            IsActive = true,
            MembershipDateUtc = membershipDateUtc ?? DateTime.UtcNow,
            Individual = profile,
            IndividualId = profile.Id
        };

        await _unitOfWork.IndividualProfiles.AddAsync(profile, cancellationToken);
        await _unitOfWork.AccountParties.AddAsync(party, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);

        return party;
    }

    public async Task<AccountParty> CreateOrganizationAsync(
        OrganizationProfile profile,
        DateTime? membershipDateUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        NormalizeOrganization(profile);

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);
        await EnsureTaxIdUniqueAsync(profile.TaxId, excludedProfileId: null, cancellationToken);

        var party = new AccountParty
        {
            PartyType = PartyType.Organization,
            IsActive = true,
            MembershipDateUtc = membershipDateUtc ?? DateTime.UtcNow,
            Organization = profile,
            OrganizationId = profile.Id
        };

        await _unitOfWork.OrganizationProfiles.AddAsync(profile, cancellationToken);
        await _unitOfWork.AccountParties.AddAsync(party, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);

        return party;
    }

    // ------------------------------------------------------------------
    // Update
    // ------------------------------------------------------------------

    public async Task<AccountParty> UpdateIndividualAsync(
        Guid partyId,
        IndividualProfile profile,
        DateTime? membershipDateUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        NormalizeIndividual(profile);

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        var party = await _unitOfWork.AccountParties.Query()
            .Include(p => p.Individual)
            .FirstOrDefaultAsync(p => p.Id == partyId, cancellationToken)
            ?? throw new KeyNotFoundException($"طرف حساب با شناسه {partyId} یافت نشد.");

        if (party.PartyType != PartyType.Individual || party.Individual == null)
            throw new InvalidOperationException("طرف حساب انتخاب‌شده از نوع حقیقی نیست.");

        // Copy only the editable fields onto the tracked entity.
        var stored = party.Individual;
        await EnsureNationalIdUniqueAsync(profile.NationalId, excludedProfileId: stored.Id, cancellationToken);

        stored.FirstName = profile.FirstName;
        stored.LastName = profile.LastName;
        stored.FatherName = profile.FatherName;
        stored.NationalId = profile.NationalId;
        stored.PhoneNumber = profile.PhoneNumber;
        stored.Email = profile.Email;
        stored.Address = profile.Address;
        stored.ExternalBankCardOrIban = profile.ExternalBankCardOrIban;

        if (membershipDateUtc.HasValue)
        {
            party.MembershipDateUtc = membershipDateUtc.Value;
            _unitOfWork.AccountParties.Update(party);
        }

        _unitOfWork.IndividualProfiles.Update(stored);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);

        return party;
    }

    public async Task<AccountParty> UpdateOrganizationAsync(
        Guid partyId,
        OrganizationProfile profile,
        DateTime? membershipDateUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        NormalizeOrganization(profile);

        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        var party = await _unitOfWork.AccountParties.Query()
            .Include(p => p.Organization)
            .FirstOrDefaultAsync(p => p.Id == partyId, cancellationToken)
            ?? throw new KeyNotFoundException($"طرف حساب با شناسه {partyId} یافت نشد.");

        if (party.PartyType != PartyType.Organization || party.Organization == null)
            throw new InvalidOperationException("طرف حساب انتخاب‌شده از نوع سازمانی نیست.");

        var stored = party.Organization;
        await EnsureTaxIdUniqueAsync(profile.TaxId, excludedProfileId: stored.Id, cancellationToken);

        stored.LegalName = profile.LegalName;
        stored.TradeName = profile.TradeName;
        stored.RegistrationNumber = profile.RegistrationNumber;
        stored.TaxId = profile.TaxId;
        stored.PhoneNumber = profile.PhoneNumber;
        stored.Email = profile.Email;
        stored.Address = profile.Address;
        stored.ExternalBankCardOrIban = profile.ExternalBankCardOrIban;

        if (membershipDateUtc.HasValue)
        {
            party.MembershipDateUtc = membershipDateUtc.Value;
            _unitOfWork.AccountParties.Update(party);
        }

        _unitOfWork.OrganizationProfiles.Update(stored);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);

        return party;
    }

    // ------------------------------------------------------------------
    // Query
    // ------------------------------------------------------------------

    public async Task<AccountParty?> GetByIdAsync(Guid partyId, CancellationToken cancellationToken = default)
    {
        return await _unitOfWork.AccountParties.Query()
            .Include(p => p.Individual)
            .Include(p => p.Organization)
            .FirstOrDefaultAsync(p => p.Id == partyId, cancellationToken);
    }

    public async Task<IReadOnlyList<AccountParty>> SearchAsync(
        string? query = null,
        PartyType? partyType = null,
        bool? isActive = true,
        CancellationToken cancellationToken = default)
    {
        var q = _unitOfWork.AccountParties.Query()
            .Include(p => p.Individual)
            .Include(p => p.Organization)
            .AsQueryable();

        if (partyType.HasValue)
            q = q.Where(p => p.PartyType == partyType.Value);

        if (isActive.HasValue)
            q = q.Where(p => p.IsActive == isActive.Value);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            var digitTerm = NormalizeDigits(term) ?? term;

            q = q.Where(p =>
                (p.Individual != null &&
                    ((p.Individual.FirstName + " " + p.Individual.LastName).Contains(term) ||
                     (p.Individual.FatherName != null && p.Individual.FatherName.Contains(term)) ||
                     (p.Individual.NationalId != null && p.Individual.NationalId.Contains(digitTerm)) ||
                     (p.Individual.PhoneNumber != null && p.Individual.PhoneNumber.Contains(digitTerm)))) ||
                (p.Organization != null &&
                    (p.Organization.LegalName.Contains(term) ||
                     (p.Organization.TradeName != null && p.Organization.TradeName.Contains(term)) ||
                     (p.Organization.RegistrationNumber != null && p.Organization.RegistrationNumber.Contains(digitTerm)) ||
                     (p.Organization.TaxId != null && p.Organization.TaxId.Contains(digitTerm)) ||
                     (p.Organization.PhoneNumber != null && p.Organization.PhoneNumber.Contains(digitTerm)))));
        }

        // DisplayName is not a database column, so we sort by the underlying columns
        // (individual last name, or organization legal name) to keep the ordering translatable to SQL.
        return await q
            .OrderBy(p => p.Individual != null ? p.Individual.LastName : p.Organization!.LegalName)
            .ToListAsync(cancellationToken);
    }

    // ------------------------------------------------------------------
    // Status
    // ------------------------------------------------------------------

    public async Task SetActiveStatusAsync(Guid partyId, bool isActive, CancellationToken cancellationToken = default)
    {
        await using var dbTransaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        var party = await _unitOfWork.AccountParties.GetByIdAsync(partyId, cancellationToken)
            ?? throw new KeyNotFoundException($"طرف حساب با شناسه {partyId} یافت نشد.");

        party.IsActive = isActive;
        _unitOfWork.AccountParties.Update(party);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>
    /// Validates the required fields and trims every text field of the profile in place.
    /// Optional fields that are blank are converted to null.
    /// </summary>
    private static void NormalizeIndividual(IndividualProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.FirstName))
            throw new ArgumentException("نام عضو الزامی است.", nameof(profile));

        if (string.IsNullOrWhiteSpace(profile.LastName))
            throw new ArgumentException("نام خانوادگی عضو الزامی است.", nameof(profile));

        profile.FirstName = profile.FirstName.Trim();
        profile.LastName = profile.LastName.Trim();
        profile.FatherName = Clean(profile.FatherName);
        profile.NationalId = NormalizeIdentifier(profile.NationalId);
        profile.PhoneNumber = NormalizeDigits(Clean(profile.PhoneNumber));
        profile.Email = Clean(profile.Email);
        profile.Address = Clean(profile.Address);
        profile.ExternalBankCardOrIban = NormalizeIdentifier(profile.ExternalBankCardOrIban);
    }

    /// <summary>
    /// Validates the required fields and trims every text field of the profile in place.
    /// Optional fields that are blank are converted to null.
    /// </summary>
    private static void NormalizeOrganization(OrganizationProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.LegalName))
            throw new ArgumentException("نام سازمان الزامی است.", nameof(profile));

        profile.LegalName = profile.LegalName.Trim();
        profile.TradeName = Clean(profile.TradeName);
        profile.RegistrationNumber = NormalizeIdentifier(profile.RegistrationNumber);
        profile.TaxId = NormalizeIdentifier(profile.TaxId);
        profile.PhoneNumber = NormalizeDigits(Clean(profile.PhoneNumber));
        profile.Email = Clean(profile.Email);
        profile.Address = Clean(profile.Address);
        profile.ExternalBankCardOrIban = NormalizeIdentifier(profile.ExternalBankCardOrIban);
    }

    private async Task EnsureNationalIdUniqueAsync(
        string? nationalId,
        Guid? excludedProfileId,
        CancellationToken cancellationToken)
    {
        if (nationalId is null)
            return;

        var exists = await _unitOfWork.IndividualProfiles.Query()
            .AnyAsync(i => i.NationalId == nationalId && (excludedProfileId == null || i.Id != excludedProfileId),
                cancellationToken);
        if (exists)
            throw new InvalidOperationException("عضو دیگری با همین کد ملی قبلاً ثبت شده است.");
    }

    private async Task EnsureTaxIdUniqueAsync(
        string? taxId,
        Guid? excludedProfileId,
        CancellationToken cancellationToken)
    {
        if (taxId is null)
            return;

        var exists = await _unitOfWork.OrganizationProfiles.Query()
            .AnyAsync(o => o.TaxId == taxId && (excludedProfileId == null || o.Id != excludedProfileId),
                cancellationToken);
        if (exists)
            throw new InvalidOperationException("سازمان دیگری با همین شناسه ملی / اقتصادی قبلاً ثبت شده است.");
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeIdentifier(string? value)
    {
        var normalized = NormalizeDigits(Clean(value));
        if (normalized is null)
            return null;

        var canonical = new string(normalized.Where(ch => !char.IsWhiteSpace(ch) && ch != '-').ToArray());
        return canonical.Length == 0 ? null : canonical.ToUpperInvariant();
    }

    private static string? NormalizeDigits(string? value)
    {
        if (value is null)
            return null;

        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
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