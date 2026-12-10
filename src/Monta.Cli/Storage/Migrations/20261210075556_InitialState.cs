using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Monta.Cli.Storage.Migrations
{
    /// <inheritdoc />
    public partial class InitialState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Credentials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    EncryptedTokens = table.Column<byte[]>(type: "BLOB", nullable: false),
                    RefreshPending = table.Column<bool>(type: "INTEGER", nullable: false),
                    ExternalKey = table.Column<bool>(type: "INTEGER", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Credentials", x => x.Id);
                }
            );

            migrationBuilder.CreateTable(
                name: "LatestCharges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    ChargeId = table.Column<long>(type: "INTEGER", nullable: false),
                    ChargePointId = table.Column<long>(type: "INTEGER", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LatestCharges", x => x.Id);
                }
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "Credentials");

            migrationBuilder.DropTable(name: "LatestCharges");
        }
    }
}
