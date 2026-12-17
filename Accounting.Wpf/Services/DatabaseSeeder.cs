using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Accounting.Core.Data;
using Accounting.Core.Models;
using Accounting.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Wpf.Services;

/// <summary>
/// Seeds realistic Iranian Qard al-Hasan fund data on first launch using the real Accounting.Core services,
/// guaranteeing full Real/Virtual balance reconciliation.
/// </summary>
public sealed class DatabaseSeeder
{
    private readonly AccountingDbContext _db;
    private readonly IPartyService _partyService;
    private readonly IRealAccountService _realAccountService;
    private readonly IVirtualAccountService _virtualAccountService;
    private readonly ITransactionService _transactionService;
    private readonly IScheduledTaskService _taskService;
    private readonly IFundContextService _fundContext;

    public DatabaseSeeder(
        AccountingDbContext db,
        IPartyService partyService,
        IRealAccountService realAccountService,
        IVirtualAccountService virtualAccountService,
        ITransactionService transactionService,
        IScheduledTaskService taskService,
        IFundContextService fundContext)
    {
        _db = db;
        _partyService = partyService;
        _realAccountService = realAccountService;
        _virtualAccountService = virtualAccountService;
        _transactionService = transactionService;
        _taskService = taskService;
        _fundContext = fundContext;
    }

    public async Task SeedIfEmptyAsync()
    {
        if (await _db.AccountParties.AnyAsync())
            return;

        // 1. Fund party & singleton virtual pools
        var fundParty = await _fundContext.GetOrCreateFundPartyAsync();
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.UnallocatedHolding);
        var generalPool = await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.FundGeneralPool);
        var membershipPool = await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.MembershipFees);
        var installmentsPool = await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.LoanInstallments);
        await _virtualAccountService.GetOrCreateSingletonAsync(VirtualAccountType.OverpaymentRefundHolding);

        // 2. Real-world accounts (Banks & Cash Box)
        var melliBank = await _realAccountService.CreateAsync(new RealAccount
        {
            Title = "حساب جاری بانک ملی (شعبه مرکزی)",
            BankName = "بانک ملی ایران",
            AccountOrCardNumber = "6037991755401122"
        });

        var mellatBank = await _realAccountService.CreateAsync(new RealAccount
        {
            Title = "حساب قرض‌الحسنه بانک ملت",
            BankName = "بانک ملت",
            AccountOrCardNumber = "6104337810204455"
        });

        var cashBox = await _realAccountService.CreateAsync(new RealAccount
        {
            Title = "صندوق نقدی دفتر مرکزی",
            BankName = "نقدی",
            AccountOrCardNumber = null
        });

        // 3. Organization donor / founder + 10 Iranian members
        var charityDonor = await _partyService.CreateOrganizationAsync(new OrganizationProfile
        {
            LegalName = "موسسه خیریه نورالهدی",
            TradeName = "بنیاد خیرین نور",
            TaxId = "14005522119",
            PhoneNumber = "02144556677",
            Address = "تهران، بلوار کشاورز"
        });

        var memberSpecs = new[]
        {
            ("علیرضا", "محمدی", "0014582190", "09123451020", "6037991100223344", 120_000_000m),
            ("فاطمه زهرا", "کریمی", "0082341122", "09124567890", "6104337700112233", 85_000_000m),
            ("حسین", "رضایی‌نیا", "0067812345", "09125543210", "5892101122334455", 65_000_000m),
            ("مریم", "حسینی", "0451239876", "09127788990", "6219861044556677", 95_000_000m),
            ("مهدی", "باقری", "1284567891", "09131122334", "6274121188990011", 50_000_000m),
            ("سارا", "طاهری", "0019876543", "09126655443", "6037691522334455", 72_000_000m),
            ("محمدجواد", "صادقی", "0934561234", "09153344556", "5022291099887766", 110_000_000m),
            ("نرگس", "احمدی", "2291234567", "09172233445", "6221061233445566", 45_000_000m),
            ("رضا", "موسوی", "0054321987", "09129988771", "6396071144556677", 80_000_000m),
            ("زهرا", "قاسمی", "0381234560", "09128877660", "6037991877665544", 60_000_000m)
        };

        var members = new List<(AccountParty Party, VirtualAccount Savings)>();
        for (int i = 0; i < memberSpecs.Length; i++)
        {
            var spec = memberSpecs[i];
            var party = await _partyService.CreateIndividualAsync(new IndividualProfile
            {
                FirstName = spec.Item1,
                LastName = spec.Item2,
                NationalId = spec.Item3,
                PhoneNumber = spec.Item4,
                ExternalBankCardOrIban = spec.Item5
            });

            var savings = await _virtualAccountService.CreateAsync(new VirtualAccount
            {
                Title = $"پس‌انداز {spec.Item1} {spec.Item2}",
                AccountType = VirtualAccountType.MemberPersonalBalance,
                OwnerPartyId = party.Id
            });

            members.Add((party, savings));

            // Initial savings deposit
            var targetReal = i % 3 == 0 ? mellatBank : melliBank;
            await _transactionService.RecordInboundAndAllocateAsync(
                new Transaction
                {
                    Amount = spec.Item6,
                    SourcePartyId = party.Id,
                    DestinationPartyId = fundParty.Id,
                    DestinationRealAccountId = targetReal.Id,
                    PaymentMethod = PaymentMethodDisplay.CardToCard,
                    TrackingCode = $"SAV-{140501 + i}",
                    Description = $"سپرده‌گذاری اولیه {spec.Item1} {spec.Item2}",
                    OccurredAtUtc = DateTime.UtcNow.AddDays(-160 + i * 3)
                },
                savings.Id);

            // Membership fee contribution
            await _transactionService.RecordInboundAndAllocateAsync(
                new Transaction
                {
                    Amount = 3_000_000m,
                    SourcePartyId = party.Id,
                    DestinationPartyId = fundParty.Id,
                    DestinationRealAccountId = cashBox.Id,
                    PaymentMethod = PaymentMethodDisplay.Cash,
                    TrackingCode = $"FEE-{140501 + i}",
                    Description = $"حق عضویت سالانه {spec.Item1} {spec.Item2}",
                    OccurredAtUtc = DateTime.UtcNow.AddDays(-155 + i * 3)
                },
                membershipPool.Id);
        }

        // 4. Seed initial fund capital into Bank Melli -> FundGeneralPool
        await _transactionService.RecordInboundAndAllocateAsync(
            new Transaction
            {
                Amount = 1_500_000_000m,
                SourcePartyId = charityDonor.Id,
                DestinationPartyId = fundParty.Id,
                DestinationRealAccountId = melliBank.Id,
                PaymentMethod = PaymentMethodDisplay.PayaOrSatna,
                TrackingCode = "CAP-14050001",
                Description = "سرمایه وقف و امانی اولیه جهت اعطای وام قرض‌الحسنه",
                OccurredAtUtc = DateTime.UtcNow.AddDays(-180)
            },
            generalPool.Id);

        // 5. One unallocated deposit so operator can test Allocation workflow in Journal Drawer
        await _transactionService.RecordInboundAsync(new Transaction
        {
            Amount = 25_000_000m,
            SourcePartyId = members[0].Party.Id,
            DestinationPartyId = fundParty.Id,
            DestinationRealAccountId = mellatBank.Id,
            PaymentMethod = PaymentMethodDisplay.CardToCard,
            TrackingCode = "UNALLOC-9941",
            Description = "واریزی بدون شرح مشخص (منتظر تخصیص حسابدار)",
            OccurredAtUtc = DateTime.UtcNow.AddHours(-3)
        });

        // 6. Loans & Installments
        var (loan1, _) = await _transactionService.RecordLoanAndDisburseAsync(
            borrowerPartyId: members[2].Party.Id,
            fundPartyId: fundParty.Id,
            sourceRealAccountId: melliBank.Id,
            sourceVirtualAccountId: generalPool.Id,
            loanTitle: "وام قرض‌الحسنه ازدواج",
            principalAmount: 300_000_000m,
            installmentCount: 12,
            firstInstallmentDueUtc: DateTime.UtcNow.AddMonths(-5),
            usePersianMonthlySchedule: true,
            paymentMethod: PaymentMethodDisplay.PayaOrSatna,
            trackingCode: "LN-9001",
            notes: "وام قرض‌الحسنه با کارمزد صفر درصد");

        var (loan2, _) = await _transactionService.RecordLoanAndDisburseAsync(
            borrowerPartyId: members[4].Party.Id,
            fundPartyId: fundParty.Id,
            sourceRealAccountId: melliBank.Id,
            sourceVirtualAccountId: generalPool.Id,
            loanTitle: "وام ضروری درمان",
            principalAmount: 150_000_000m,
            installmentCount: 10,
            firstInstallmentDueUtc: DateTime.UtcNow.AddMonths(-3),
            usePersianMonthlySchedule: true,
            paymentMethod: PaymentMethodDisplay.BankTransfer,
            trackingCode: "LN-9002",
            notes: "تصویب هیئت امنا");

        await _transactionService.RecordLoanAndDisburseAsync(
            borrowerPartyId: members[7].Party.Id,
            fundPartyId: fundParty.Id,
            sourceRealAccountId: melliBank.Id,
            sourceVirtualAccountId: generalPool.Id,
            loanTitle: "وام حمایت اشتغال‌زایی",
            principalAmount: 200_000_000m,
            installmentCount: 10,
            firstInstallmentDueUtc: DateTime.UtcNow.AddDays(-10),
            usePersianMonthlySchedule: true,
            paymentMethod: PaymentMethodDisplay.PayaOrSatna,
            trackingCode: "LN-9003");

        await _transactionService.RecordLoanAndDisburseAsync(
            borrowerPartyId: members[1].Party.Id,
            fundPartyId: fundParty.Id,
            sourceRealAccountId: melliBank.Id,
            sourceVirtualAccountId: generalPool.Id,
            loanTitle: "وام تعمیرات مسکن اعضا",
            principalAmount: 180_000_000m,
            installmentCount: 12,
            firstInstallmentDueUtc: DateTime.UtcNow.AddDays(5),
            usePersianMonthlySchedule: true,
            paymentMethod: PaymentMethodDisplay.BankTransfer,
            trackingCode: "LN-9004");

        // 7. Collect first 4 installments of loan1 (leaving 5th overdue and 6th upcoming) and 2 installments of loan2
        var loan1Installments = await _taskService.SearchAsync(parentTaskId: loan1.Id);
        foreach (var inst in loan1Installments.Take(4))
        {
            await _transactionService.RecordInboundAndAllocateAsync(
                new Transaction
                {
                    Amount = inst.ExpectedAmount!.Value,
                    SourcePartyId = members[2].Party.Id,
                    DestinationPartyId = fundParty.Id,
                    DestinationRealAccountId = melliBank.Id,
                    PaymentMethod = PaymentMethodDisplay.CardToCard,
                    TrackingCode = $"PAY-{inst.Id.ToString()[..6].ToUpperInvariant()}",
                    Description = $"وصول {inst.Title}",
                    OccurredAtUtc = inst.ScheduledAtUtc
                },
                installmentsPool.Id,
                inst.ExpectedAmount!.Value,
                inst.Id);
        }

        var loan2Installments = await _taskService.SearchAsync(parentTaskId: loan2.Id);
        foreach (var inst in loan2Installments.Take(2))
        {
            await _transactionService.RecordInboundAndAllocateAsync(
                new Transaction
                {
                    Amount = inst.ExpectedAmount!.Value,
                    SourcePartyId = members[4].Party.Id,
                    DestinationPartyId = fundParty.Id,
                    DestinationRealAccountId = mellatBank.Id,
                    PaymentMethod = PaymentMethodDisplay.OnlineGateway,
                    TrackingCode = $"PAY-{inst.Id.ToString()[..6].ToUpperInvariant()}",
                    Description = $"وصول {inst.Title}",
                    OccurredAtUtc = inst.ScheduledAtUtc
                },
                installmentsPool.Id,
                inst.ExpectedAmount!.Value,
                inst.Id);
        }

        // Partial payment on 3rd installment of loan2 -> InProgress
        if (loan2Installments.Count > 2)
        {
            var third = loan2Installments[2];
            var partialAmount = Math.Floor((third.ExpectedAmount ?? 15_000_000m) / 2m);
            await _transactionService.RecordInboundAndAllocateAsync(
                new Transaction
                {
                    Amount = partialAmount,
                    SourcePartyId = members[4].Party.Id,
                    DestinationPartyId = fundParty.Id,
                    DestinationRealAccountId = mellatBank.Id,
                    PaymentMethod = PaymentMethodDisplay.CardToCard,
                    TrackingCode = "PART-4021",
                    Description = $"پرداخت علی‌الحساب {third.Title}",
                    OccurredAtUtc = DateTime.UtcNow.AddDays(-2)
                },
                installmentsPool.Id,
                partialAmount,
                third.Id);
        }

        // 8. Refresh overdue statuses
        await _taskService.MarkOverdueTasksAsync();
    }
}
