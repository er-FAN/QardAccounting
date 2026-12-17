using Accounting.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Core.Data;

/// <summary>
/// Entity Framework Core DbContext configured for SQLite with decimal-to-TEXT conversions,
/// referential integrity rules, and check constraints.
/// </summary>
public class AccountingDbContext : DbContext
{
    public AccountingDbContext(DbContextOptions<AccountingDbContext> options)
        : base(options)
    {
    }

    public DbSet<AccountParty> AccountParties => Set<AccountParty>();
    public DbSet<IndividualProfile> IndividualProfiles => Set<IndividualProfile>();
    public DbSet<OrganizationProfile> OrganizationProfiles => Set<OrganizationProfile>();
    public DbSet<RealAccount> RealAccounts => Set<RealAccount>();
    public DbSet<VirtualAccount> VirtualAccounts => Set<VirtualAccount>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<ScheduledTask> ScheduledTasks => Set<ScheduledTask>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanInstallment> LoanInstallments => Set<LoanInstallment>();
    public DbSet<MembershipFee> MembershipFees => Set<MembershipFee>();
    public DbSet<VirtualTransaction> VirtualTransactions => Set<VirtualTransaction>();
    public DbSet<SmsSettings> SmsSettings => Set<SmsSettings>();
    public DbSet<SmsLog> SmsLogs => Set<SmsLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // 1. AccountParty configuration
        modelBuilder.Entity<AccountParty>(entity =>
        {
            entity.HasOne(p => p.Individual)
                  .WithMany(i => i.AccountParties)
                  .HasForeignKey(p => p.IndividualId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(p => p.Organization)
                  .WithMany(o => o.AccountParties)
                  .HasForeignKey(p => p.OrganizationId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_AccountParty_ExactOneProfile",
                "([PartyType] = 1 AND [IndividualId] IS NOT NULL AND [OrganizationId] IS NULL) OR " +
                "([PartyType] = 2 AND [OrganizationId] IS NOT NULL AND [IndividualId] IS NULL)"));

            entity.HasIndex(p => p.IndividualId);
            entity.HasIndex(p => p.OrganizationId);
        });

        modelBuilder.Entity<IndividualProfile>(entity =>
        {
            entity.HasIndex(i => i.NationalId)
                  .IsUnique()
                  .HasFilter("[NationalId] IS NOT NULL");
        });

        modelBuilder.Entity<OrganizationProfile>(entity =>
        {
            entity.HasIndex(o => o.TaxId)
                  .IsUnique()
                  .HasFilter("[TaxId] IS NOT NULL");
        });

        // 2. RealAccount & VirtualAccount configuration
        modelBuilder.Entity<RealAccount>(entity =>
        {
            entity.Property(r => r.CurrentBalance)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");
        });

        modelBuilder.Entity<RealAccount>()
        .HasIndex(a => a.AccountOrCardNumber)
        .IsUnique()
        .HasFilter("[AccountOrCardNumber] IS NOT NULL");

        modelBuilder.Entity<VirtualAccount>(entity =>
        {
            entity.Property(v => v.Balance)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.HasOne(v => v.OwnerParty)
                  .WithMany(p => p.VirtualAccounts)
                  .HasForeignKey(v => v.OwnerPartyId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(v => v.OwnerPartyId);
            entity.HasIndex(v => v.AccountType);
        });

        // 3. Transaction configuration
        modelBuilder.Entity<Transaction>(entity =>
        {
            entity.Property(tr => tr.Amount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.HasOne(tr => tr.SourceParty)
                  .WithMany(p => p.OutgoingTransactions)
                  .HasForeignKey(tr => tr.SourcePartyId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(tr => tr.DestinationParty)
                  .WithMany(p => p.IncomingTransactions)
                  .HasForeignKey(tr => tr.DestinationPartyId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(tr => tr.SourceRealAccount)
                  .WithMany()
                  .HasForeignKey(tr => tr.SourceRealAccountId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(tr => tr.DestinationRealAccount)
                  .WithMany()
                  .HasForeignKey(tr => tr.DestinationRealAccountId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(tr => tr.ReversedTransaction)
                  .WithMany()
                  .HasForeignKey(tr => tr.ReversedTransactionId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint(
                    "CK_Transaction_DifferentParties",
                    "[Direction] = 3 OR [SourcePartyId] <> [DestinationPartyId]");

                t.HasCheckConstraint(
                    "CK_Transaction_RealAccountPresence",
                    "([Direction] = 1 AND [DestinationRealAccountId] IS NOT NULL) OR " +
                    "([Direction] = 2 AND [SourceRealAccountId] IS NOT NULL) OR " +
                    "([Direction] = 3 AND [SourceRealAccountId] IS NOT NULL AND [DestinationRealAccountId] IS NOT NULL)");
            });

            entity.HasIndex(tr => tr.OccurredAtUtc);
            entity.HasIndex(tr => tr.SourcePartyId);
            entity.HasIndex(tr => tr.DestinationPartyId);
            entity.HasIndex(tr => tr.Status);
        });

        // 4. ScheduledTask (hierarchical parent/child tasks)
        modelBuilder.Entity<ScheduledTask>(entity =>
        {
            entity.Property(t => t.ExpectedAmount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.HasOne(t => t.ParentTask)
                  .WithMany(p => p.ChildTasks)
                  .HasForeignKey(t => t.ParentTaskId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(t => t.AssigneeParty)
                  .WithMany(p => p.AssignedTasks)
                  .HasForeignKey(t => t.AssigneePartyId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(t => new { t.Status, t.ScheduledAtUtc });
            entity.HasIndex(t => t.ParentTaskId);
            entity.HasIndex(t => t.AssigneePartyId);
        });

        // 5. VirtualTransaction (ledger movements replacing TransactionAllocation)
        modelBuilder.Entity<VirtualTransaction>(entity =>
        {
            entity.Property(vt => vt.Amount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.HasOne(vt => vt.SourceVirtualAccount)
                  .WithMany(v => v.OutgoingVirtualTransactions)
                  .HasForeignKey(vt => vt.SourceVirtualAccountId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(vt => vt.DestinationVirtualAccount)
                  .WithMany(v => v.IncomingVirtualTransactions)
                  .HasForeignKey(vt => vt.DestinationVirtualAccountId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(vt => vt.RelatedTransaction)
                  .WithMany(tr => tr.VirtualTransactions)
                  .HasForeignKey(vt => vt.RelatedTransactionId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(vt => vt.ScheduledTask)
                  .WithMany(st => st.VirtualTransactions)
                  .HasForeignKey(vt => vt.ScheduledTaskId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(vt => vt.ReversedVirtualTransaction)
                  .WithMany()
                  .HasForeignKey(vt => vt.ReversedVirtualTransactionId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_VirtualTransaction_DifferentAccounts",
                "([SourceVirtualAccountId] IS NULL OR [DestinationVirtualAccountId] IS NULL) OR ([SourceVirtualAccountId] <> [DestinationVirtualAccountId])"));

            entity.HasIndex(vt => vt.OccurredAtUtc);
            entity.HasIndex(vt => vt.SourceVirtualAccountId);
            entity.HasIndex(vt => vt.DestinationVirtualAccountId);
            entity.HasIndex(vt => vt.RelatedTransactionId);
            entity.HasIndex(vt => vt.ScheduledTaskId);
        });

        // 6. Loan (1:0..1 extension of ScheduledTaskType.LoanParent)
        modelBuilder.Entity<Loan>(entity =>
        {
            entity.Property(l => l.PrincipalAmount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.Property(l => l.AdminFeePercent)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.Property(l => l.AdminFeeAmount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.Property(l => l.TotalRepayableAmount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.HasOne(l => l.ScheduledTask)
                  .WithOne(t => t.LoanDetail)
                  .HasForeignKey<Loan>(l => l.ScheduledTaskId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(l => l.BorrowerParty)
                  .WithMany(p => p.Loans)
                  .HasForeignKey(l => l.BorrowerPartyId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(l => l.DisbursementTransaction)
                  .WithMany()
                  .HasForeignKey(l => l.DisbursementTransactionId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(l => l.SourceVirtualAccount)
                  .WithMany()
                  .HasForeignKey(l => l.SourceVirtualAccountId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(l => l.ScheduledTaskId).IsUnique();
            entity.HasIndex(l => l.LoanNumber).IsUnique();
            entity.HasIndex(l => l.BorrowerPartyId);
            entity.HasIndex(l => l.DisbursementTransactionId);
            entity.HasIndex(l => l.SourceVirtualAccountId);
        });

        // 7. LoanInstallment (1:0..1 extension of ScheduledTaskType.LoanInstallment, 1:N child of Loan)
        modelBuilder.Entity<LoanInstallment>(entity =>
        {
            entity.Property(i => i.ScheduledAmount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.Property(i => i.PrincipalPortion)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.Property(i => i.FeePortion)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.Property(i => i.LatePenaltyAmount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.HasOne(i => i.ScheduledTask)
                  .WithOne(t => t.InstallmentDetail)
                  .HasForeignKey<LoanInstallment>(i => i.ScheduledTaskId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(i => i.Loan)
                  .WithMany(l => l.Installments)
                  .HasForeignKey(i => i.LoanId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(i => i.ScheduledTaskId).IsUnique();
            entity.HasIndex(i => new { i.LoanId, i.InstallmentNumber })
                  .IsUnique()
                  .HasFilter("[LoanId] IS NOT NULL");
            entity.HasIndex(i => i.DueDateUtc);
        });

        // 8. MembershipFee (1:0..1 extension of ScheduledTaskType.MembershipFee)
        modelBuilder.Entity<MembershipFee>(entity =>
        {
            entity.Property(m => m.Amount)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.HasOne(m => m.ScheduledTask)
                  .WithOne(t => t.MembershipFeeDetail)
                  .HasForeignKey<MembershipFee>(m => m.ScheduledTaskId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(m => m.MemberParty)
                  .WithMany(p => p.MembershipFees)
                  .HasForeignKey(m => m.MemberPartyId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(m => m.ScheduledTaskId).IsUnique();
            entity.HasIndex(m => m.MemberPartyId);
            entity.HasIndex(m => new { m.MemberPartyId, m.PeriodYear, m.PeriodMonth });
            entity.HasIndex(m => m.DueDateUtc);
        });

        // 9. SmsSettings (singleton Kavenegar configuration & Persian templates)
        modelBuilder.Entity<SmsSettings>(entity =>
        {
            entity.HasKey(s => s.Id);
        });

        // 10. SmsLog (SMS dispatch history & Kavenegar delivery status tracking)
        modelBuilder.Entity<SmsLog>(entity =>
        {
            entity.Property(s => s.Cost)
                  .HasConversion<string>()
                  .HasColumnType("TEXT");

            entity.HasOne(s => s.RecipientParty)
                  .WithMany()
                  .HasForeignKey(s => s.RecipientPartyId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(s => s.CreatedAtUtc);
            entity.HasIndex(s => s.Status);
            entity.HasIndex(s => s.EventType);
            entity.HasIndex(s => s.RecipientPartyId);
            entity.HasIndex(s => s.KavenegarMessageId);
            entity.HasIndex(s => new { s.RelatedScheduledTaskId, s.EventType, s.ReminderOffsetDays });
        });
    }
}