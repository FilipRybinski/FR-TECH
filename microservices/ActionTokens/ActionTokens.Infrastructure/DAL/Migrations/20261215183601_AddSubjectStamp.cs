using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ActionTokens.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261215183601_AddSubjectStamp : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SubjectStamp",
            table: "ActionTokens",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SubjectStamp",
            table: "ActionTokens");
    }
}
