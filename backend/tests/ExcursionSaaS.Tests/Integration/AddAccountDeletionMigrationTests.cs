using ExcursionSaaS.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Net;
using System.Net.Http.Json;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Uses its own database, because it moves the schema back to the previous migration.</summary>
public class AddAccountDeletionMigrationTests
{
    private const string Current = "AddAccountDeletion";

    private static Task Migrate(ApiFactory api, string? target) => api.WithDbAsync(db => db.GetService<IMigrator>().MigrateAsync(target));

    private static Task Execute(ApiFactory api, FormattableString sql) => api.WithDbAsync(db => db.Database.ExecuteSqlAsync(sql));

    private static async Task<List<T>> Read<T>(ApiFactory api, FormattableString sql)
    {
        List<T> rows = [];
        await api.WithDbAsync(async db => rows = await db.Database.SqlQuery<T>(sql).ToListAsync());
        return rows;
    }

    [MySqlFact]
    public async Task Existing_data_stays_active_and_a_rollback_never_brings_a_deleted_account_back()
    {
        var api = new ApiFactory();
        try
        {
            string previous = null!;
            await api.WithDbAsync(db =>
            {
                var all = db.Database.GetMigrations().ToList();
                previous = all[all.FindIndex(m => m.EndsWith(Current)) - 1];
                return Task.CompletedTask;
            });
            await Migrate(api, previous);
            var hash = new PasswordHasher().Hash("password1");
            await Execute(api, $"""
                INSERT INTO `User` (`Id`, `Name`, `Surname`, `Username`, `Email`, `PasswordHash`, `Role`, `CreatedAt`, `isEmailVerified`)
                VALUES (1, 'Ana', 'Anic', 'existing', 'existing@example.test', {hash}, 'User', UTC_TIMESTAMP(), 1),
                       (2, 'Mina', 'Minic', 'second', 'second@example.test', {hash}, 'Admin', UTC_TIMESTAMP(), 1)
                """);
            await Execute(api, $"""
                INSERT INTO `Organisation` (`Id`, `OrganisationName`, `OrganisationDescription`, `OrganisationLogo`, `OwnerId`, `Visibility`, `Status`, `SubscriptionType`, `CreatedAt`)
                VALUES (1, 'Tours', 'About', '', 1, 'Public', 'Active', 'Free', UTC_TIMESTAMP())
                """);
            await Execute(api, $"""
                INSERT INTO `OrganisationMember` (`OrganisationId`, `MemberId`, `Role`, `PaymentStatus`, `JoinedAt`)
                VALUES (1, 1, 'Owner', 'Paid', UTC_TIMESTAMP()), (1, 2, 'Manager', 'Free', UTC_TIMESTAMP())
                """);
            await Execute(api, $"INSERT INTO `AuditLog` (`EntityName`, `EntityId`, `Action`, `UserId`, `Username`, `Timestamp`) VALUES ('User', '1', 1, 1, 'existing', UTC_TIMESTAMP())");

            await Migrate(api, null);

            Assert.Equal(2, Assert.Single(await Read<long>(api, $"SELECT COUNT(*) AS `Value` FROM `User` WHERE `DeactivatedAt` IS NULL AND `DeletionDueAt` IS NULL")));
            Assert.Equal((2L, 1L), (Assert.Single(await Read<long>(api, $"SELECT COUNT(*) AS `Value` FROM `OrganisationMember`")), Assert.Single(await Read<long>(api, $"SELECT COUNT(*) AS `Value` FROM `AuditLog`"))));
            var client = api.CreateApiClient();
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/Auth/login", new { username = "existing", password = "password1" })).StatusCode);
            await api.WithDbAsync(db => db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaEnabledAt, DateTime.UtcNow))); // The owner needs it.
            Assert.Contains("\"isSuspended\":false", await client.GetStringAsync("/api/Organisation/1"));

            // Only one open offer per organisation, and both dates or none.
            await Execute(api, $"INSERT INTO `OwnershipOffer` (`OrganisationId`, `CandidateId`, `IsChosenByOwner`, `Status`, `CreatedAt`, `ExpiresAt`) VALUES (1, 2, 0, 'Declined', UTC_TIMESTAMP(), UTC_TIMESTAMP()), (1, 2, 0, 'Pending', UTC_TIMESTAMP(), UTC_TIMESTAMP())");
            await Assert.ThrowsAnyAsync<Exception>(() => Execute(api, $"INSERT INTO `OwnershipOffer` (`OrganisationId`, `CandidateId`, `IsChosenByOwner`, `Status`, `CreatedAt`, `ExpiresAt`) VALUES (1, 2, 0, 'Pending', UTC_TIMESTAMP(), UTC_TIMESTAMP())"));
            await Assert.ThrowsAnyAsync<Exception>(() => Execute(api, $"UPDATE `User` SET `DeactivatedAt` = UTC_TIMESTAMP() WHERE `Id` = 1"));

            // With a deleted account, the rollback stops before it changes anything.
            await Execute(api, $"UPDATE `User` SET `DeactivatedAt` = UTC_TIMESTAMP(), `DeletionDueAt` = UTC_TIMESTAMP() WHERE `Id` = 1");
            var error = await Assert.ThrowsAnyAsync<Exception>(() => Migrate(api, previous));
            Assert.Contains("deleted_accounts_exist", error.ToString());
            Assert.Equal(2, Assert.Single(await Read<long>(api, $"SELECT COUNT(*) AS `Value` FROM `OwnershipOffer`")));

            await Execute(api, $"UPDATE `User` SET `DeactivatedAt` = NULL, `DeletionDueAt` = NULL");
            await Migrate(api, previous);
            Assert.Equal(["existing", "second"], await Read<string>(api, $"SELECT `Username` AS `Value` FROM `User` ORDER BY `Id`"));
            Assert.Equal(0, Assert.Single(await Read<long>(api, $"SELECT COUNT(*) AS `Value` FROM information_schema.columns WHERE table_schema = DATABASE() AND column_name = 'DeactivatedAt'")));

            await Migrate(api, null); // And it can be applied again.
        }
        finally
        {
            await ((IAsyncLifetime)api).DisposeAsync();
        }
    }
}
