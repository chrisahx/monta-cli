using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monta.Cli.Storage.Migrations
{
    /// <inheritdoc />
    public partial class KeyProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "ExternalKey",
                table: "Credentials",
                newName: "KeyProvider"
            );

            migrationBuilder.CreateTable(
                name: "KeyCleanups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    KeyProvider = table.Column<int>(type: "INTEGER", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KeyCleanups", x => x.Id);
                }
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "KeyCleanups");

            migrationBuilder.RenameColumn(
                name: "KeyProvider",
                table: "Credentials",
                newName: "ExternalKey"
            );
        }
    }
}
