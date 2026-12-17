using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accounting.Core.Data.Migrations;

/// <inheritdoc />
public partial class _20261217113000_AddLoanInstallmentAndMembershipFeeTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Loans",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ScheduledTaskId = table.Column<Guid>(type: "TEXT", nullable: false),
                BorrowerPartyId = table.Column<Guid>(type: "TEXT", nullable: false),
                DisbursementTransactionId = table.Column<Guid>(type: "TEXT", nullable: true),
                SourceVirtualAccountId = table.Column<Guid>(type: "TEXT", nullable: true),
                LoanNumber = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                PrincipalAmount = table.Column<string>(type: "TEXT", nullable: false),
                AdminFeePercent = table.Column<string>(type: "TEXT", nullable: false),
                AdminFeeAmount = table.Column<string>(type: "TEXT", nullable: false),
                TotalRepayableAmount = table.Column<string>(type: "TEXT", nullable: false),
                InstallmentCount = table.Column<int>(type: "INTEGER", nullable: false),
                IntervalDays = table.Column<int>(type: "INTEGER", nullable: false),
                UsePersianMonthlySchedule = table.Column<bool>(type: "INTEGER", nullable: false),
                DisbursedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                FirstDueDateUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                GuarantorName = table.Column<string>(type: "TEXT", maxLength: 150, nullable: true),
                CollateralDescription = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Loans", x => x.Id);
                table.ForeignKey(
                    name: "FK_Loans_AccountParties_BorrowerPartyId",
                    column: x => x.BorrowerPartyId,
                    principalTable: "AccountParties",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Loans_ScheduledTasks_ScheduledTaskId",
                    column: x => x.ScheduledTaskId,
                    principalTable: "ScheduledTasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Loans_Transactions_DisbursementTransactionId",
                    column: x => x.DisbursementTransactionId,
                    principalTable: "Transactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Loans_VirtualAccounts_SourceVirtualAccountId",
                    column: x => x.SourceVirtualAccountId,
                    principalTable: "VirtualAccounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MembershipFees",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ScheduledTaskId = table.Column<Guid>(type: "TEXT", nullable: false),
                MemberPartyId = table.Column<Guid>(type: "TEXT", nullable: false),
                FeeType = table.Column<int>(type: "INTEGER", nullable: false),
                PeriodYear = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodMonth = table.Column<int>(type: "INTEGER", nullable: true),
                PeriodTitle = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Amount = table.Column<string>(type: "TEXT", nullable: false),
                DueDateUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                PaidAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MembershipFees", x => x.Id);
                table.ForeignKey(
                    name: "FK_MembershipFees_AccountParties_MemberPartyId",
                    column: x => x.MemberPartyId,
                    principalTable: "AccountParties",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MembershipFees_ScheduledTasks_ScheduledTaskId",
                    column: x => x.ScheduledTaskId,
                    principalTable: "ScheduledTasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LoanInstallments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ScheduledTaskId = table.Column<Guid>(type: "TEXT", nullable: false),
                LoanId = table.Column<Guid>(type: "TEXT", nullable: true),
                InstallmentNumber = table.Column<int>(type: "INTEGER", nullable: false),
                TotalInstallmentsCount = table.Column<int>(type: "INTEGER", nullable: false),
                ScheduledAmount = table.Column<string>(type: "TEXT", nullable: false),
                PrincipalPortion = table.Column<string>(type: "TEXT", nullable: false),
                FeePortion = table.Column<string>(type: "TEXT", nullable: false),
                LatePenaltyAmount = table.Column<string>(type: "TEXT", nullable: false),
                DueDateUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                PaidAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoanInstallments", x => x.Id);
                table.ForeignKey(
                    name: "FK_LoanInstallments_Loans_LoanId",
                    column: x => x.LoanId,
                    principalTable: "Loans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LoanInstallments_ScheduledTasks_ScheduledTaskId",
                    column: x => x.ScheduledTaskId,
                    principalTable: "ScheduledTasks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LoanInstallments_DueDateUtc",
            table: "LoanInstallments",
            column: "DueDateUtc");

        migrationBuilder.CreateIndex(
            name: "IX_LoanInstallments_LoanId_InstallmentNumber",
            table: "LoanInstallments",
            columns: new[] { "LoanId", "InstallmentNumber" },
            unique: true,
            filter: "[LoanId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_LoanInstallments_ScheduledTaskId",
            table: "LoanInstallments",
            column: "ScheduledTaskId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Loans_BorrowerPartyId",
            table: "Loans",
            column: "BorrowerPartyId");

        migrationBuilder.CreateIndex(
            name: "IX_Loans_DisbursementTransactionId",
            table: "Loans",
            column: "DisbursementTransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_Loans_LoanNumber",
            table: "Loans",
            column: "LoanNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Loans_ScheduledTaskId",
            table: "Loans",
            column: "ScheduledTaskId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Loans_SourceVirtualAccountId",
            table: "Loans",
            column: "SourceVirtualAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_MembershipFees_DueDateUtc",
            table: "MembershipFees",
            column: "DueDateUtc");

        migrationBuilder.CreateIndex(
            name: "IX_MembershipFees_MemberPartyId",
            table: "MembershipFees",
            column: "MemberPartyId");

        migrationBuilder.CreateIndex(
            name: "IX_MembershipFees_MemberPartyId_PeriodYear_PeriodMonth",
            table: "MembershipFees",
            columns: new[] { "MemberPartyId", "PeriodYear", "PeriodMonth" });

        migrationBuilder.CreateIndex(
            name: "IX_MembershipFees_ScheduledTaskId",
            table: "MembershipFees",
            column: "ScheduledTaskId",
            unique: true);

        // Backfill existing ScheduledTasks rows into the 1-to-0..1 specialized extension tables
        migrationBuilder.Sql(@"
INSERT INTO Loans (
    Id, ScheduledTaskId, BorrowerPartyId, DisbursementTransactionId, SourceVirtualAccountId,
    LoanNumber, Title, PrincipalAmount, AdminFeePercent, AdminFeeAmount, TotalRepayableAmount,
    InstallmentCount, IntervalDays, UsePersianMonthlySchedule, DisbursedAtUtc, FirstDueDateUtc,
    GuarantorName, CollateralDescription, Notes, CreatedAtUtc
)
SELECT
    upper(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-' || substr('89AB', (abs(random()) % 4) + 1, 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))),
    st.Id,
    st.AssigneePartyId,
    NULL,
    NULL,
    'LN-' || printf('%04d', 1000 + ROW_NUMBER() OVER (ORDER BY st.ScheduledAtUtc, st.Id)),
    st.Title,
    COALESCE(st.ExpectedAmount, '0'),
    '0',
    '0',
    COALESCE(st.ExpectedAmount, '0'),
    COALESCE((SELECT COUNT(*) FROM ScheduledTasks c WHERE c.ParentTaskId = st.Id AND c.TaskType = 2), 0),
    30,
    1,
    NULL,
    st.ScheduledAtUtc,
    NULL,
    NULL,
    st.Notes,
    st.ScheduledAtUtc
FROM ScheduledTasks st
WHERE st.TaskType = 1
  AND NOT EXISTS (SELECT 1 FROM Loans existing WHERE existing.ScheduledTaskId = st.Id);

INSERT INTO LoanInstallments (
    Id, ScheduledTaskId, LoanId, InstallmentNumber, TotalInstallmentsCount,
    ScheduledAmount, PrincipalPortion, FeePortion, LatePenaltyAmount, DueDateUtc, PaidAtUtc, Notes
)
SELECT
    upper(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-' || substr('89AB', (abs(random()) % 4) + 1, 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))),
    st.Id,
    l.Id,
    CASE WHEN st.ParentTaskId IS NOT NULL THEN ROW_NUMBER() OVER (PARTITION BY st.ParentTaskId ORDER BY st.ScheduledAtUtc, st.Id) ELSE 1 END,
    CASE WHEN st.ParentTaskId IS NOT NULL THEN COUNT(*) OVER (PARTITION BY st.ParentTaskId) ELSE 1 END,
    COALESCE(st.ExpectedAmount, '0'),
    COALESCE(st.ExpectedAmount, '0'),
    '0',
    '0',
    st.ScheduledAtUtc,
    st.CompletedAtUtc,
    st.Notes
FROM ScheduledTasks st
LEFT JOIN Loans l ON l.ScheduledTaskId = st.ParentTaskId
WHERE st.TaskType = 2
  AND NOT EXISTS (SELECT 1 FROM LoanInstallments existing WHERE existing.ScheduledTaskId = st.Id);

INSERT INTO MembershipFees (
    Id, ScheduledTaskId, MemberPartyId, FeeType, PeriodYear, PeriodMonth, PeriodTitle,
    Amount, DueDateUtc, PaidAtUtc, Notes
)
SELECT
    upper(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-' || substr('89AB', (abs(random()) % 4) + 1, 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))),
    st.Id,
    st.AssigneePartyId,
    1,
    NULL,
    NULL,
    NULL,
    COALESCE(st.ExpectedAmount, '0'),
    st.ScheduledAtUtc,
    st.CompletedAtUtc,
    st.Notes
FROM ScheduledTasks st
WHERE st.TaskType = 3
  AND NOT EXISTS (SELECT 1 FROM MembershipFees existing WHERE existing.ScheduledTaskId = st.Id);
");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LoanInstallments");

        migrationBuilder.DropTable(
            name: "MembershipFees");

        migrationBuilder.DropTable(
            name: "Loans");
    }
}
