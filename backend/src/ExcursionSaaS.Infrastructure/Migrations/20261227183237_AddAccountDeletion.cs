using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExcursionSaaS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeactivatedAt",
                table: "User",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletionDueAt",
                table: "User",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OwnershipOffer",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    OrganisationId = table.Column<int>(type: "int", nullable: false),
                    CandidateId = table.Column<int>(type: "int", nullable: false),
                    IsChosenByOwner = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReminderSentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PendingOrganisationId = table.Column<int>(type: "int", nullable: true, computedColumnSql: "CASE WHEN `Status` = 'Pending' THEN `OrganisationId` END", stored: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnershipOffer", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnershipOffer_Organisation_OrganisationId",
                        column: x => x.OrganisationId,
                        principalTable: "Organisation",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OwnershipOffer_User_CandidateId",
                        column: x => x.CandidateId,
                        principalTable: "User",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_User_DeletionDueAt",
                table: "User",
                column: "DeletionDueAt");

            migrationBuilder.AddCheckConstraint(
                name: "CK_User_DeactivatedWithDueDate",
                table: "User",
                sql: "(`DeactivatedAt` IS NULL) = (`DeletionDueAt` IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_UserId",
                table: "AuditLog",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_OwnershipOffer_CandidateId",
                table: "OwnershipOffer",
                column: "CandidateId");

            migrationBuilder.CreateIndex(
                name: "IX_OwnershipOffer_OrganisationId",
                table: "OwnershipOffer",
                column: "OrganisationId");

            migrationBuilder.CreateIndex(
                name: "IX_OwnershipOffer_PendingOrganisationId",
                table: "OwnershipOffer",
                column: "PendingOrganisationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OwnershipOffer_Status_ExpiresAt",
                table: "OwnershipOffer",
                columns: new[] { "Status", "ExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous version does not know about deleted accounts, so they would work again and never be deleted.
            // This statement fails if there is one, before anything has changed. See docs/database.md.
            migrationBuilder.Sql(
                "ALTER TABLE `User` ADD CONSTRAINT `CK_Rollback_stopped_deleted_accounts_exist` CHECK (`DeactivatedAt` IS NULL);");
            migrationBuilder.Sql(
                "ALTER TABLE `User` DROP CHECK `CK_Rollback_stopped_deleted_accounts_exist`;");
            // It could not read this value either.
            migrationBuilder.Sql("DELETE FROM `UserCode` WHERE `Purpose` = 'AccountDelete';");

            migrationBuilder.DropTable(
                name: "OwnershipOffer");

            migrationBuilder.DropIndex(
                name: "IX_User_DeletionDueAt",
                table: "User");

            migrationBuilder.DropCheckConstraint(
                name: "CK_User_DeactivatedWithDueDate",
                table: "User");

            migrationBuilder.DropIndex(
                name: "IX_AuditLog_UserId",
                table: "AuditLog");

            migrationBuilder.DropColumn(
                name: "DeactivatedAt",
                table: "User");

            migrationBuilder.DropColumn(
                name: "DeletionDueAt",
                table: "User");
        }
    }
}
