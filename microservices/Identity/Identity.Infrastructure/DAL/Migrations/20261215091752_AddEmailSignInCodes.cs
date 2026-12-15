using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261215091752_AddEmailSignInCodes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_UserSessions_Method",
            table: "UserSessions");

        migrationBuilder.CreateTable(
            name: "SignInCodes",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                CodeHash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                KeyProtected = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                ConsumedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                IssuedCount = table.Column<int>(type: "integer", nullable: false),
                IssueWindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignInCodes", x => x.UserId);
                table.ForeignKey(
                    name: "FK_SignInCodes_Identities_UserId",
                    column: x => x.UserId,
                    principalTable: "Identities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_UserSessions_Method",
            table: "UserSessions",
            sql: "\"Method\" IN ('password', 'google', 'email-code')");

        migrationBuilder.CreateIndex(
            name: "IX_SignInCodes_ExpiresAt",
            table: "SignInCodes",
            column: "ExpiresAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SignInCodes");

        migrationBuilder.DropCheckConstraint(
            name: "CK_UserSessions_Method",
            table: "UserSessions");

        // Sessions started with a code have no place in the old constraint; a session is only a record of how it began.
        migrationBuilder.Sql("UPDATE \"UserSessions\" SET \"Method\" = 'password' WHERE \"Method\" = 'email-code';");

        migrationBuilder.AddCheckConstraint(
            name: "CK_UserSessions_Method",
            table: "UserSessions",
            sql: "\"Method\" IN ('password', 'google')");
    }
}
