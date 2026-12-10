using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261206153555_AdminPanel : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "AccessChangedAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "AccessStamp",
            table: "Identities",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<string>(
            name: "BlockReason",
            table: "Identities",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "BlockedAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "BlockedById",
            table: "Identities",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "BlockedUntil",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "DeletedAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "DeletedById",
            table: "Identities",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "LastSeenAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "LastSignInAt",
            table: "Identities",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "ShowBlockReason",
            table: "Identities",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "AdminAuditEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TargetUserId = table.Column<Guid>(type: "uuid", nullable: false),
                ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                ActorName = table.Column<string>(type: "character varying(101)", maxLength: 101, nullable: true),
                Action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                DetailsJson = table.Column<string>(type: "jsonb", nullable: true),
                At = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AdminAuditEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_AdminAuditEntries_Identities_TargetUserId",
                    column: x => x.TargetUserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UserDeniedModules",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Module = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserDeniedModules", x => new { x.UserId, x.Module });
                table.ForeignKey(
                    name: "FK_UserDeniedModules_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Identities_AccessChangedAt",
            table: "Identities",
            column: "AccessChangedAt");

        migrationBuilder.CreateIndex(
            name: "IX_Identities_CreatedAt_Id",
            table: "Identities",
            columns: new[] { "CreatedAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Identities_DeletedAt",
            table: "Identities",
            column: "DeletedAt");

        migrationBuilder.CreateIndex(
            name: "IX_AdminAuditEntries_TargetUserId_At_Id",
            table: "AdminAuditEntries",
            columns: new[] { "TargetUserId", "At", "Id" });

        // Existing accounts get random stamps like new ones (the default above is the same zero GUID for everybody).
        migrationBuilder.Sql("""UPDATE "Identities" SET "AccessStamp" = gen_random_uuid();""");

        // Decision D1 (2026-12-06): only User and Administrator. Moderators become Users; the stamp changes, so their
        // tokens (role claim "Moderator") are refused and renewed with the new role at the next IsAuthorized.
        migrationBuilder.Sql("""
            UPDATE "Identities"
            SET "RoleId" = (SELECT "Id" FROM "Roles" WHERE "Name" = 'User'),
                "AccessStamp" = gen_random_uuid(),
                "AccessChangedAt" = now() AT TIME ZONE 'utc'
            WHERE "RoleId" IN (SELECT "Id" FROM "Roles" WHERE "Name" = 'Moderator');
            DELETE FROM "Roles" WHERE "Name" = 'Moderator';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The role comes back, but former moderators stay Users: who was one is not recorded anywhere.
        migrationBuilder.Sql("""
            INSERT INTO "Roles" ("Id", "Name")
            SELECT gen_random_uuid(), 'Moderator'
            WHERE NOT EXISTS (SELECT 1 FROM "Roles" WHERE "Name" = 'Moderator');
            """);

        // Accounts deleted in the panel would come back to life without the column: remove them as the purge would.
        migrationBuilder.Sql("""DELETE FROM "Identities" WHERE "DeletedAt" IS NOT NULL;""");

        migrationBuilder.DropTable(
            name: "AdminAuditEntries");

        migrationBuilder.DropTable(
            name: "UserDeniedModules");

        migrationBuilder.DropIndex(
            name: "IX_Identities_AccessChangedAt",
            table: "Identities");

        migrationBuilder.DropIndex(
            name: "IX_Identities_CreatedAt_Id",
            table: "Identities");

        migrationBuilder.DropIndex(
            name: "IX_Identities_DeletedAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "AccessChangedAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "AccessStamp",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "BlockReason",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "BlockedAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "BlockedById",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "BlockedUntil",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "DeletedAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "DeletedById",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "LastSeenAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "LastSignInAt",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "ShowBlockReason",
            table: "Identities");
    }
}
