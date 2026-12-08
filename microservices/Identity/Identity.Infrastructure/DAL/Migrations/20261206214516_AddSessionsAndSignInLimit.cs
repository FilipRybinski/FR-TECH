using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261206214516_AddSessionsAndSignInLimit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // New tables only (docs/archive/CLEANUP-AND-SESSION.md § 4). Sessions from before have no refresh token: they end
        // when their JWT expires and the user signs in once more.
        migrationBuilder.CreateTable(
            name: "RefreshTokens",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                TokenHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                RememberMe = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                FamilyExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ReplacedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                ReplacedById = table.Column<Guid>(type: "uuid", nullable: true),
                RevokedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RefreshTokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_RefreshTokens_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SignInAttempts",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                FailedCount = table.Column<int>(type: "integer", nullable: false),
                WindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                LockedUntil = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignInAttempts", x => x.Key);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_ExpiresAt",
            table: "RefreshTokens",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_FamilyId",
            table: "RefreshTokens",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_TokenHash",
            table: "RefreshTokens",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RefreshTokens_UserId",
            table: "RefreshTokens",
            column: "UserId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RefreshTokens");

        migrationBuilder.DropTable(
            name: "SignInAttempts");
    }
}
