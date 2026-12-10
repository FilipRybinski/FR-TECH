using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notification.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261206154316_AdminSends : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AuthorName",
            table: "Notifications",
            type: "character varying(101)",
            maxLength: 101,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "BatchId",
            table: "Notifications",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "WithdrawnAt",
            table: "Notifications",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "NotificationBatches",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                CreatedById = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedByName = table.Column<string>(type: "character varying(101)", maxLength: 101, nullable: true),
                Total = table.Column<int>(type: "integer", nullable: false),
                Sent = table.Column<int>(type: "integer", nullable: false),
                Failed = table.Column<int>(type: "integer", nullable: false),
                Emailed = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationBatches", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_BatchId",
            table: "Notifications",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_NotificationBatches_CreatedAt",
            table: "NotificationBatches",
            column: "CreatedAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Without the column a withdrawn announcement would show up again for everybody: remove it instead.
        migrationBuilder.Sql("""DELETE FROM "Notifications" WHERE "WithdrawnAt" IS NOT NULL;""");

        migrationBuilder.DropTable(
            name: "NotificationBatches");

        migrationBuilder.DropIndex(
            name: "IX_Notifications_BatchId",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "AuthorName",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "BatchId",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "WithdrawnAt",
            table: "Notifications");
    }
}
