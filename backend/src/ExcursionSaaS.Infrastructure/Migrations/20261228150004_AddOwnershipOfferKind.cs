using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExcursionSaaS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOwnershipOfferKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "OwnershipOffer",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "OwnerLeft") // Every offer so far was made after a deleted account.
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous version does not know these offers. An open one would block the offers after a deleted account.
            migrationBuilder.Sql("UPDATE `OwnershipOffer` SET `Status` = 'Cancelled', `ClosedAt` = UTC_TIMESTAMP() WHERE `Kind` = 'Transfer' AND `Status` = 'Pending';");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "OwnershipOffer");
        }
    }
}
