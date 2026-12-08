using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notification.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261206213323_RemoveUserMessages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // User-to-user messages were removed from the product (decision 2026-12-06, docs/archive/CLEANUP-AND-SESSION.md § 2):
        // their rows go too; per-user states are deleted by the cascade on NotificationStates.
        migrationBuilder.Sql("""DELETE FROM "Notifications" WHERE "Type" = 'User';""");

        migrationBuilder.DropIndex(
            name: "IX_Notifications_SenderId_CreatedAt",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "SenderInitials",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "SenderName",
            table: "Notifications");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Restores the empty columns only: deleted messages are not brought back.
        migrationBuilder.AddColumn<string>(
            name: "SenderInitials",
            table: "Notifications",
            type: "character varying(4)",
            maxLength: 4,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SenderName",
            table: "Notifications",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_SenderId_CreatedAt",
            table: "Notifications",
            columns: new[] { "SenderId", "CreatedAt" });
    }
}
