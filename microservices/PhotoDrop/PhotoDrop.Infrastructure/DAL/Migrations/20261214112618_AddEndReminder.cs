using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PhotoDrop.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261214112618_AddEndReminder : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "EndReminderEnabled",
            table: "Events",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "EndReminderSentAt",
            table: "Events",
            type: "timestamp without time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Events_ClosesAt_EndReminderDue",
            table: "Events",
            column: "ClosesAt",
            filter: "\"EndReminderEnabled\" AND \"EndReminderSentAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Events_ClosesAt_EndReminderDue",
            table: "Events");

        migrationBuilder.DropColumn(
            name: "EndReminderEnabled",
            table: "Events");

        migrationBuilder.DropColumn(
            name: "EndReminderSentAt",
            table: "Events");
    }
}
