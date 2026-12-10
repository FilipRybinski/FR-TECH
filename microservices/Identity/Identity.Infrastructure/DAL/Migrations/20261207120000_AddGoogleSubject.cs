using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.DAL.Migrations;

public partial class AddGoogleSubject : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "GoogleSubject", table: "Identities", type: "character varying(255)", maxLength: 255, nullable: true);
        migrationBuilder.CreateIndex(name: "IX_Identities_GoogleSubject", table: "Identities", column: "GoogleSubject", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Identities_GoogleSubject", table: "Identities");
        migrationBuilder.DropColumn(name: "GoogleSubject", table: "Identities");
    }
}
