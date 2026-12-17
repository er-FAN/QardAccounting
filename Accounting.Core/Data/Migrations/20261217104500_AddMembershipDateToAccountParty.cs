using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accounting.Core.Data.Migrations;

/// <inheritdoc />
public partial class _20261217104500_AddMembershipDateToAccountParty : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "MembershipDateUtc",
            table: "AccountParties",
            type: "TEXT",
            nullable: false,
            defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc));

        migrationBuilder.Sql("UPDATE AccountParties SET MembershipDateUtc = CreatedAtUtc;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "MembershipDateUtc",
            table: "AccountParties");
    }
}
