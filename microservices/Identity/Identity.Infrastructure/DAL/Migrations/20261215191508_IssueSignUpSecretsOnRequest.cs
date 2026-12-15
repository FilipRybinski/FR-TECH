using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261215191508_IssueSignUpSecretsOnRequest : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_SignUpTickets_Method_Material",
            table: "SignUpTickets");

        // Nothing writes tickets yet and they live minutes: a ticket made before the key column cannot be used.
        migrationBuilder.Sql("DELETE FROM \"SignUpTickets\";");

        migrationBuilder.AddColumn<string>(
            name: "KeyProtected",
            table: "SignUpTickets",
            type: "character varying(512)",
            maxLength: 512,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_SignUpTickets_Method_Material",
            table: "SignUpTickets",
            sql: "(\"Method\" = 'Code' AND \"SecretHash\" IS NULL AND (\"CodeHash\" IS NULL) = (\"KeyProtected\" IS NULL)) OR (\"Method\" = 'Link' AND \"CodeHash\" IS NULL AND \"KeyProtected\" IS NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_SignUpTickets_Method_Material",
            table: "SignUpTickets");

        migrationBuilder.DropColumn(
            name: "KeyProtected",
            table: "SignUpTickets");

        // Tickets without their secret did not exist before this migration.
        migrationBuilder.Sql("DELETE FROM \"SignUpTickets\";");

        migrationBuilder.AddCheckConstraint(
            name: "CK_SignUpTickets_Method_Material",
            table: "SignUpTickets",
            sql: "(\"Method\" = 'Code' AND \"CodeHash\" IS NOT NULL AND \"SecretHash\" IS NULL) OR (\"Method\" = 'Link' AND \"SecretHash\" IS NOT NULL AND \"CodeHash\" IS NULL)");
    }
}
