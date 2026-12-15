using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261215185747_AddSignUpTickets : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Admitted",
            table: "SignInCodeRequests",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "ForSignUp",
            table: "SignInCodeRequests",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "Language",
            table: "SignInCodeRequests",
            type: "character varying(8)",
            maxLength: 8,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "SignUpCounters",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                WindowStartedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                Count = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignUpCounters", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "SignUpTickets",
            columns: table => new
            {
                Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                Method = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                CodeHash = table.Column<byte[]>(type: "bytea", nullable: true),
                SecretHash = table.Column<byte[]>(type: "bytea", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ConsumedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SignUpTickets", x => x.Email);
                table.CheckConstraint("CK_SignUpTickets_Method_Material", "(\"Method\" = 'Code' AND \"CodeHash\" IS NOT NULL AND \"SecretHash\" IS NULL) OR (\"Method\" = 'Link' AND \"SecretHash\" IS NOT NULL AND \"CodeHash\" IS NULL)");
            });

        migrationBuilder.CreateIndex(
            name: "IX_SignUpCounters_WindowStartedAt",
            table: "SignUpCounters",
            column: "WindowStartedAt");

        migrationBuilder.CreateIndex(
            name: "IX_SignUpTickets_ExpiresAt",
            table: "SignUpTickets",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_SignUpTickets_RequestId",
            table: "SignUpTickets",
            column: "RequestId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SignUpTickets_SecretHash",
            table: "SignUpTickets",
            column: "SecretHash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SignUpCounters");

        migrationBuilder.DropTable(
            name: "SignUpTickets");

        migrationBuilder.DropColumn(
            name: "Admitted",
            table: "SignInCodeRequests");

        migrationBuilder.DropColumn(
            name: "ForSignUp",
            table: "SignInCodeRequests");

        migrationBuilder.DropColumn(
            name: "Language",
            table: "SignInCodeRequests");
    }
}
