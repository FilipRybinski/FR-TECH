using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notification.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261215090416_AuthorEmailInsteadOfName : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Names of the authors are dropped for good (decision 2026-12-15, docs/ARCHITECTURE.md § 3.2 D-U2): this database
        // has no e-mails to put in their place, so old rows show no author; new sends store the administrator's address.
        migrationBuilder.DropColumn(
            name: "AuthorName",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "CreatedByName",
            table: "NotificationBatches");

        migrationBuilder.AddColumn<string>(
            name: "AuthorEmail",
            table: "Notifications",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CreatedByEmail",
            table: "NotificationBatches",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AuthorEmail",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "CreatedByEmail",
            table: "NotificationBatches");

        migrationBuilder.AddColumn<string>(
            name: "AuthorName",
            table: "Notifications",
            type: "character varying(101)",
            maxLength: 101,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CreatedByName",
            table: "NotificationBatches",
            type: "character varying(101)",
            maxLength: 101,
            nullable: true);
    }
}
