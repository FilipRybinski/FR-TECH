using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PhotoDrop.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261208110002_OwnerSuspended : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "OwnerSuspendedAt",
            table: "Events",
            type: "timestamp without time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "OwnerSuspendedAt",
            table: "Events");
    }
}
