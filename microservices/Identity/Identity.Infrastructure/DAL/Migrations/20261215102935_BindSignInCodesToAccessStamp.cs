using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261215102935_BindSignInCodesToAccessStamp : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Codes live ten minutes; the ones in the table were made for no access stamp and with a key of the old purpose.
        migrationBuilder.Sql("DELETE FROM \"SignInCodes\";");

        migrationBuilder.AddColumn<Guid>(
            name: "AccessStamp",
            table: "SignInCodes",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<int>(
            name: "DailyCount",
            table: "SignInCodes",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "DailyWindowStartedAt",
            table: "SignInCodes",
            type: "timestamp without time zone",
            nullable: false,
            defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AccessStamp",
            table: "SignInCodes");

        migrationBuilder.DropColumn(
            name: "DailyCount",
            table: "SignInCodes");

        migrationBuilder.DropColumn(
            name: "DailyWindowStartedAt",
            table: "SignInCodes");
    }
}
