using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

/// <inheritdoc />
public partial class _20261215155232_ReserveSignInAttempts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateSequence(
            name: "SignInReservationNumbers");

        migrationBuilder.AddColumn<long>(
            name: "LockReservation",
            table: "SignInAttempts",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long[]>(
            name: "Reservations",
            table: "SignInAttempts",
            type: "bigint[]",
            nullable: false,
            defaultValueSql: "ARRAY[]::bigint[]");

        // Existing failures count toward the current window but have no caller that can return them.
        // Zero cannot be issued by the new sequence. Existing lockout deadlines remain in place.
        migrationBuilder.Sql("""
            UPDATE "SignInAttempts"
            SET "Reservations" = array_fill(0::bigint, ARRAY["FailedCount"])
            WHERE "FailedCount" > 0;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LockReservation",
            table: "SignInAttempts");

        migrationBuilder.DropColumn(
            name: "Reservations",
            table: "SignInAttempts");

        migrationBuilder.DropSequence(
            name: "SignInReservationNumbers");
    }
}
