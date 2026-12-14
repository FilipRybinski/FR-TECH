using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261214134741_AddKnownBrowsers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "KnownBrowsers",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                BrowserHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FirstSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                LastSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KnownBrowsers", x => new { x.UserId, x.BrowserHash });
                table.ForeignKey(
                    name: "FK_KnownBrowsers_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_KnownBrowsers_LastSeenAt",
            table: "KnownBrowsers",
            column: "LastSeenAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "KnownBrowsers");
    }
}
