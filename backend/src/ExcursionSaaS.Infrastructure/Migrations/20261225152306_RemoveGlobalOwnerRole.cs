using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExcursionSaaS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveGlobalOwnerRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Tokens contain the role, and the API no longer knows Owner. Increasing SessionVersion in the same
            // statement refuses those tokens, so the users sign in again. Organisations and memberships stay unchanged.
            migrationBuilder.Sql(
                "UPDATE `User` SET `Role` = 'User', `SessionVersion` = `SessionVersion` + 1 WHERE `Role` = 'Owner';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Up does not record who was an Owner. The previous version needs that role to list and create
            // organisations, so it goes to every User who owns one now, including people who never had it. A former
            // Owner without an organisation stays a User and can take the role back with change-role in that version.
            // Sessions are revoked again, because their tokens contain the old role.
            migrationBuilder.Sql(
                "UPDATE `User` SET `Role` = 'Owner', `SessionVersion` = `SessionVersion` + 1 " +
                "WHERE `Role` = 'User' AND EXISTS (SELECT 1 FROM `Organisation` WHERE `Organisation`.`OwnerId` = `User`.`Id`);");
        }
    }
}
