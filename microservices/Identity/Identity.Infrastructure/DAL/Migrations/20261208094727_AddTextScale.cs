using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261208094727_AddTextScale : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "TextScale",
            table: "UserPreferences",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            // Backfill: every existing account gets the standard size (D-U9). The default stays on the column so rows
            // inserted by the previous version during a rolling deploy are valid too; the model sets the value itself.
            defaultValue: "md");

        migrationBuilder.AddCheckConstraint(
            name: "CK_UserPreferences_TextScale",
            table: "UserPreferences",
            sql: " \"TextScale\" IN ('sm', 'md', 'lg', 'xl') ");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_UserPreferences_TextScale",
            table: "UserPreferences");

        migrationBuilder.DropColumn(
            name: "TextScale",
            table: "UserPreferences");
    }
}
