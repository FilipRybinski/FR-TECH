using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mailer.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261209151015_AddMailgunDeliveries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MailgunDeliveries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EventKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReplayTokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Recipient = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                OccurredAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MailgunDeliveries", x => x.Id);
                table.CheckConstraint("CK_MailgunDeliveries_Status", "\"Status\" IN ('delivered', 'temporary_fail', 'permanent_fail')");
            });

        migrationBuilder.CreateIndex(
            name: "IX_MailgunDeliveries_EventKey",
            table: "MailgunDeliveries",
            column: "EventKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MailgunDeliveries_OccurredAt_Id",
            table: "MailgunDeliveries",
            columns: new[] { "OccurredAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_MailgunDeliveries_ReplayTokenHash",
            table: "MailgunDeliveries",
            column: "ReplayTokenHash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MailgunDeliveries");
    }
}
