using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261206212211_AddDashboardLayout : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DashboardLayouts",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Desktop = table.Column<string>(type: "jsonb", nullable: false),
                Mobile = table.Column<string>(type: "jsonb", nullable: true),
                Version = table.Column<int>(type: "integer", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DashboardLayouts", x => x.UserId);
                table.ForeignKey(
                    name: "FK_DashboardLayouts_Identities_UserId",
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
            name: "DashboardLayouts");
    }
}
