using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accounting.Core.Data.Migrations;

/// <inheritdoc />
public partial class _20261217103000_AddFatherNameToIndividualProfile : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "FatherName",
            table: "IndividualProfiles",
            type: "TEXT",
            maxLength: 100,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FatherName",
            table: "IndividualProfiles");
    }
}
