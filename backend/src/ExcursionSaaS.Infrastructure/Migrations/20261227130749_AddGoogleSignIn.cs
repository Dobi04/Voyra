using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExcursionSaaS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddGoogleSignIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "User",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldMaxLength: 255)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GoogleConnectedAt",
                table: "User",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GoogleSubject",
                table: "User",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true,
                collation: "ascii_bin")
                .Annotation("MySql:CharSet", "ascii");

            migrationBuilder.CreateTable(
                name: "UsedGoogleTicket",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false, collation: "ascii_bin")
                        .Annotation("MySql:CharSet", "ascii"),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UsedGoogleTicket", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "UserPasswordAttempt",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "int", nullable: false),
                    FailedAttempts = table.Column<int>(type: "int", nullable: false),
                    LastAttemptAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserPasswordAttempt", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_UserPasswordAttempt_User_UserId",
                        column: x => x.UserId,
                        principalTable: "User",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_User_GoogleSubject",
                table: "User",
                column: "GoogleSubject",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_User_HasSignInMethod",
                table: "User",
                sql: "`PasswordHash` IS NOT NULL OR `GoogleSubject` IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_UsedGoogleTicket_ExpiresAt",
                table: "UsedGoogleTicket",
                column: "ExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Accounts without a password cannot exist in the previous version, and an empty or known password would be
            // dangerous. This statement fails if there is one, before anything has changed. See docs/database.md.
            migrationBuilder.Sql(
                "ALTER TABLE `User` ADD CONSTRAINT `CK_Rollback_stopped_accounts_without_a_password_exist` CHECK (`PasswordHash` IS NOT NULL);");
            migrationBuilder.Sql(
                "ALTER TABLE `User` DROP CHECK `CK_Rollback_stopped_accounts_without_a_password_exist`;");

            migrationBuilder.DropTable(
                name: "UsedGoogleTicket");

            migrationBuilder.DropTable(
                name: "UserPasswordAttempt");

            migrationBuilder.DropIndex(
                name: "IX_User_GoogleSubject",
                table: "User");

            migrationBuilder.DropCheckConstraint(
                name: "CK_User_HasSignInMethod",
                table: "User");

            migrationBuilder.DropColumn(
                name: "GoogleConnectedAt",
                table: "User");

            migrationBuilder.DropColumn(
                name: "GoogleSubject",
                table: "User");

            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "User",
                type: "varchar(255)",
                maxLength: 255,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldMaxLength: 255,
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }
    }
}
