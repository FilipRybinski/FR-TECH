using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261208110901_AccountSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "DeactivatedAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "GoogleEmail",
            table: "Identities",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "HasPassword",
            table: "Identities",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "PasswordChangedAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PendingEmail",
            table: "Identities",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "PendingEmailRequestedAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "TwoFactorEnabledAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "TwoFactorLastStep",
            table: "Identities",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "TwoFactorPendingAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TwoFactorPendingSecret",
            table: "Identities",
            type: "character varying(1024)",
            maxLength: 1024,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TwoFactorSecret",
            table: "Identities",
            type: "character varying(1024)",
            maxLength: 1024,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "DataProtectionKeys",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                FriendlyName = table.Column<string>(type: "text", nullable: true),
                Xml = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TwoFactorRecoveryCodes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                CodeHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                UsedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TwoFactorRecoveryCodes", x => x.Id);
                table.ForeignKey(
                    name: "FK_TwoFactorRecoveryCodes_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UserSessions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Browser = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Os = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Device = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                UserAgent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                IpAddress = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                LastSeenAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                EndsAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                RevokedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserSessions", x => x.Id);
                table.CheckConstraint("CK_UserSessions_Device", "\"Device\" IN ('desktop', 'mobile', 'tablet')");
                table.CheckConstraint("CK_UserSessions_Method", "\"Method\" IN ('password', 'google')");
                table.ForeignKey(
                    name: "FK_UserSessions_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // D-U1: until now every account had a password, but accounts created with Google got a random one the user
        // never saw. Those are the accounts with a Google id; they show "Ustaw hasło". One that was linked to Google
        // later and does know its password becomes "has password" again on its next password sign-in (SignInHandler).
        migrationBuilder.Sql("""UPDATE "Identities" SET "HasPassword" = ("GoogleSubject" IS NULL);""");

        // Sessions of the existing sign-ins (one per refresh-token family), so the FK below holds and the settings list
        // them. The device is unknown before this version: shown as "Nieznana przeglądarka".
        migrationBuilder.Sql("""
            INSERT INTO "UserSessions" ("Id", "UserId", "Method", "Browser", "Os", "Device", "CreatedAt", "LastSeenAt", "EndsAt", "RevokedAt")
            SELECT "FamilyId", min("UserId"::text)::uuid, 'password', '', '', 'desktop', min("CreatedAt"), max("CreatedAt"),
                   max("FamilyExpiresAt"),
                   CASE WHEN bool_and("RevokedAt" IS NOT NULL OR "ReplacedAt" IS NOT NULL) THEN max(coalesce("RevokedAt", "ReplacedAt")) END
            FROM "RefreshTokens"
            GROUP BY "FamilyId";
            """);

        migrationBuilder.CreateIndex(
            name: "IX_TwoFactorRecoveryCodes_UserId",
            table: "TwoFactorRecoveryCodes",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_UserSessions_EndsAt",
            table: "UserSessions",
            column: "EndsAt");

        migrationBuilder.CreateIndex(
            name: "IX_UserSessions_UserId",
            table: "UserSessions",
            column: "UserId");

        migrationBuilder.AddForeignKey(
            name: "FK_RefreshTokens_UserSessions_FamilyId",
            table: "RefreshTokens",
            column: "FamilyId",
            principalTable: "UserSessions",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_RefreshTokens_UserSessions_FamilyId",
            table: "RefreshTokens");

        migrationBuilder.DropTable(
            name: "DataProtectionKeys");

        migrationBuilder.DropTable(
            name: "TwoFactorRecoveryCodes");

        migrationBuilder.DropTable(
            name: "UserSessions");

        migrationBuilder.DropColumn(
            name: "DeactivatedAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "GoogleEmail",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "HasPassword",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "PasswordChangedAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "PendingEmail",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "PendingEmailRequestedAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "TwoFactorEnabledAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "TwoFactorLastStep",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "TwoFactorPendingAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "TwoFactorPendingSecret",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "TwoFactorSecret",
            table: "Identities");
    }
}
