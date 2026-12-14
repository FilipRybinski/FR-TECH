using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261214160616_AddSignInAlertLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SignInAlertLimits",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                WindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                SentCount = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignInAlertLimits", x => x.UserId);
                table.ForeignKey(
                    name: "FK_SignInAlertLimits_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SignInAlertLimits");
    }
}
