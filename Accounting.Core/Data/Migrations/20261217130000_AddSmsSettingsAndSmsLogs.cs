using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accounting.Core.Data.Migrations;

/// <inheritdoc />
public partial class _20261217130000_AddSmsSettingsAndSmsLogs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SmsSettings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                ApiKey = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                SenderLineNumber = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                SendOnMemberCreated = table.Column<bool>(type: "INTEGER", nullable: false),
                SendOnDeposit = table.Column<bool>(type: "INTEGER", nullable: false),
                SendOnWithdrawal = table.Column<bool>(type: "INTEGER", nullable: false),
                SendOnLoanDisbursed = table.Column<bool>(type: "INTEGER", nullable: false),
                SendOnInstallmentCollected = table.Column<bool>(type: "INTEGER", nullable: false),
                SendOnMembershipFeeCreated = table.Column<bool>(type: "INTEGER", nullable: false),
                SendOnMembershipFeeCollected = table.Column<bool>(type: "INTEGER", nullable: false),
                SendOnRealTransaction = table.Column<bool>(type: "INTEGER", nullable: false),
                EnableInstallmentDueReminder = table.Column<bool>(type: "INTEGER", nullable: false),
                InstallmentReminderDaysBefore = table.Column<int>(type: "INTEGER", nullable: false),
                SendOnInstallmentDueDay = table.Column<bool>(type: "INTEGER", nullable: false),
                EnableMembershipFeeDueReminder = table.Column<bool>(type: "INTEGER", nullable: false),
                MembershipFeeReminderDaysBefore = table.Column<int>(type: "INTEGER", nullable: false),
                SendOnMembershipFeeDueDay = table.Column<bool>(type: "INTEGER", nullable: false),
                AutoSendDueRemindersOnStartup = table.Column<bool>(type: "INTEGER", nullable: false),
                TemplateMemberCreated = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateDeposit = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateWithdrawal = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateLoanDisbursed = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateInstallmentCollected = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateMembershipFeeCreated = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateMembershipFeeCollected = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateRealTransaction = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateInstallmentDueReminder = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                TemplateMembershipFeeDueReminder = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SmsSettings", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SmsLogs",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                RecipientPartyId = table.Column<Guid>(type: "TEXT", nullable: true),
                RecipientName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                PhoneNumber = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                MessageText = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                EventType = table.Column<int>(type: "INTEGER", nullable: false),
                Status = table.Column<int>(type: "INTEGER", nullable: false),
                KavenegarMessageId = table.Column<long>(type: "INTEGER", nullable: true),
                KavenegarStatusCode = table.Column<int>(type: "INTEGER", nullable: true),
                KavenegarStatusText = table.Column<string>(type: "TEXT", maxLength: 250, nullable: true),
                SenderLineNumber = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                Cost = table.Column<string>(type: "TEXT", nullable: true),
                RelatedTransactionId = table.Column<Guid>(type: "TEXT", nullable: true),
                RelatedScheduledTaskId = table.Column<Guid>(type: "TEXT", nullable: true),
                ReminderOffsetDays = table.Column<int>(type: "INTEGER", nullable: true),
                ErrorMessage = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                SentAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                LastStatusCheckedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SmsLogs", x => x.Id);
                table.ForeignKey(
                    name: "FK_SmsLogs_AccountParties_RecipientPartyId",
                    column: x => x.RecipientPartyId,
                    principalTable: "AccountParties",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SmsLogs_CreatedAtUtc",
            table: "SmsLogs",
            column: "CreatedAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_SmsLogs_EventType",
            table: "SmsLogs",
            column: "EventType");

        migrationBuilder.CreateIndex(
            name: "IX_SmsLogs_KavenegarMessageId",
            table: "SmsLogs",
            column: "KavenegarMessageId");

        migrationBuilder.CreateIndex(
            name: "IX_SmsLogs_RecipientPartyId",
            table: "SmsLogs",
            column: "RecipientPartyId");

        migrationBuilder.CreateIndex(
            name: "IX_SmsLogs_RelatedScheduledTaskId_EventType_ReminderOffsetDays",
            table: "SmsLogs",
            columns: new[] { "RelatedScheduledTaskId", "EventType", "ReminderOffsetDays" });

        migrationBuilder.CreateIndex(
            name: "IX_SmsLogs_Status",
            table: "SmsLogs",
            column: "Status");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SmsLogs");

        migrationBuilder.DropTable(
            name: "SmsSettings");
    }
}
