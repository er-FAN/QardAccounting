using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Accounting.Core.Data;
using Accounting.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Accounting.Core.Repositories;

/// <summary>
/// Coordinates repositories and commits changes atomically as a single unit of work.
/// </summary>
public interface IUnitOfWork : IAsyncDisposable
{
    IRepository<AccountParty> AccountParties { get; }
    IRepository<IndividualProfile> IndividualProfiles { get; }
    IRepository<OrganizationProfile> OrganizationProfiles { get; }
    IRepository<RealAccount> RealAccounts { get; }
    IRepository<VirtualAccount> VirtualAccounts { get; }
    IRepository<Transaction> Transactions { get; }
    IRepository<ScheduledTask> ScheduledTasks { get; }
    IRepository<Loan> Loans { get; }
    IRepository<LoanInstallment> LoanInstallments { get; }
    IRepository<MembershipFee> MembershipFees { get; }
    IRepository<VirtualTransaction> VirtualTransactions { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<IDbContextTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel = IsolationLevel.Serializable,
        CancellationToken cancellationToken = default);
    void ClearChangeTracker();
}

/// <summary>
/// Entity Framework Core implementation of <see cref="IUnitOfWork"/>.
/// </summary>
public class UnitOfWork : IUnitOfWork
{
    private readonly AccountingDbContext _context;

    private IRepository<AccountParty>? _accountParties;
    private IRepository<IndividualProfile>? _individualProfiles;
    private IRepository<OrganizationProfile>? _organizationProfiles;
    private IRepository<RealAccount>? _realAccounts;
    private IRepository<VirtualAccount>? _virtualAccounts;
    private IRepository<Transaction>? _transactions;
    private IRepository<ScheduledTask>? _scheduledTasks;
    private IRepository<Loan>? _loans;
    private IRepository<LoanInstallment>? _loanInstallments;
    private IRepository<MembershipFee>? _membershipFees;
    private IRepository<VirtualTransaction>? _virtualTransaction;

    public UnitOfWork(AccountingDbContext context)
    {
        _context = context;
    }

    public IRepository<AccountParty> AccountParties =>
        _accountParties ??= new Repository<AccountParty>(_context);

    public IRepository<IndividualProfile> IndividualProfiles =>
        _individualProfiles ??= new Repository<IndividualProfile>(_context);

    public IRepository<OrganizationProfile> OrganizationProfiles =>
        _organizationProfiles ??= new Repository<OrganizationProfile>(_context);

    public IRepository<RealAccount> RealAccounts =>
        _realAccounts ??= new Repository<RealAccount>(_context);

    public IRepository<VirtualAccount> VirtualAccounts =>
        _virtualAccounts ??= new Repository<VirtualAccount>(_context);

    public IRepository<Transaction> Transactions =>
        _transactions ??= new Repository<Transaction>(_context);

    public IRepository<ScheduledTask> ScheduledTasks =>
        _scheduledTasks ??= new Repository<ScheduledTask>(_context);

    public IRepository<Loan> Loans =>
        _loans ??= new Repository<Loan>(_context);

    public IRepository<LoanInstallment> LoanInstallments =>
        _loanInstallments ??= new Repository<LoanInstallment>(_context);

    public IRepository<MembershipFee> MembershipFees =>
        _membershipFees ??= new Repository<MembershipFee>(_context);

    public IRepository<VirtualTransaction> VirtualTransactions =>
        _virtualTransaction ??= new Repository<VirtualTransaction>(_context);

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IDbContextTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel = IsolationLevel.Serializable,
        CancellationToken cancellationToken = default)
    {
        return await _context.Database.BeginTransactionAsync(isolationLevel, cancellationToken);
    }

    public void ClearChangeTracker()
    {
        _context.ChangeTracker.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
    }
}