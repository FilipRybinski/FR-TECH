using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261215090504_RemoveNameUseEmail : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The product no longer collects a first name or surname (decision 2026-12-15, docs/ARCHITECTURE.md § 3.2 D-U2):
        // the e-mail is the only identity. Existing names are dropped for good (Down restores empty columns only).
        migrationBuilder.AddColumn<string>(
            name: "ActorEmail",
            table: "AdminAuditEntries",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);

        // The history keeps who did it: the address of the actor's account; null when that account is gone.
        migrationBuilder.Sql("""
            UPDATE "AdminAuditEntries" AS a
            SET "ActorEmail" = i."Email"
            FROM "Identities" AS i
            WHERE a."ActorId" = i."Id";
            """);

        migrationBuilder.DropColumn(
            name: "ActorName",
            table: "AdminAuditEntries");

        migrationBuilder.DropColumn(
            name: "Name",
            table: "Identities");

        migrationBuilder.DropColumn(
            name: "Surname",
            table: "Identities");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Names are not brought back: the columns return empty. Roll the application back to the version that
        // wrote them only knowing that the history then shows no actor names.
        migrationBuilder.DropColumn(
            name: "ActorEmail",
            table: "AdminAuditEntries");

        migrationBuilder.AddColumn<string>(
            name: "Name",
            table: "Identities",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "Surname",
            table: "Identities",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "ActorName",
            table: "AdminAuditEntries",
            type: "character varying(101)",
            maxLength: 101,
            nullable: true);
    }
}
