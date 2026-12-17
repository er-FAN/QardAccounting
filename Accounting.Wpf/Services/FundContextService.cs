using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Accounting.Core.Models;
using Accounting.Core.Services;

namespace Accounting.Wpf.Services;

public interface IFundContextService
{
    string FundName { get; set; }
    decimal DefaultAdminFeePercent { get; set; }
    int DefaultInstallmentCount { get; set; }
    string DatabasePath { get; }

    void SetActiveFundParty(AccountParty party);
    Task<AccountParty> GetOrCreateFundPartyAsync(CancellationToken cancellationToken = default);
}

public sealed class FundContextService : IFundContextService
{
    private readonly IPartyService _partyService;
    private Guid? _activeFundPartyId;

    public FundContextService(IPartyService partyService, string databasePath)
    {
        _partyService = partyService;
        DatabasePath = databasePath;
    }

    public string FundName { get; set; } = "صندوق قرض‌الحسنه";
    public decimal DefaultAdminFeePercent { get; set; } = 0m;
    public int DefaultInstallmentCount { get; set; } = 12;
    public string DatabasePath { get; }

    public void SetActiveFundParty(AccountParty party)
    {
        _activeFundPartyId = party.Id;
        if (party.Organization != null && !string.IsNullOrWhiteSpace(party.Organization.LegalName))
            FundName = party.Organization.LegalName;
    }

    public async Task<AccountParty> GetOrCreateFundPartyAsync(CancellationToken cancellationToken = default)
    {
        if (_activeFundPartyId.HasValue)
        {
            var cached = await _partyService.GetByIdAsync(_activeFundPartyId.Value, cancellationToken);
            if (cached != null && cached.IsActive)
                return cached;
        }

        var orgs = await _partyService.SearchAsync(
            partyType: PartyType.Organization,
            isActive: true,
            cancellationToken: cancellationToken);

        var fund = orgs.FirstOrDefault()
            ?? throw new InvalidOperationException("اطلاعات موسسه / کاربر حقوقی ثبت نشده است. لطفاً ابتدا ثبت‌نام اولیه را انجام دهید.");

        SetActiveFundParty(fund);
        return fund;
    }
}
