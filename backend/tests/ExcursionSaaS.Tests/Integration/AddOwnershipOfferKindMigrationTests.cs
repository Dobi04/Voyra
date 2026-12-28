using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Uses its own database, because it moves the schema back to the previous migration.</summary>
public class AddOwnershipOfferKindMigrationTests
{
    private static async Task<List<string>> Read(ApiFactory api, FormattableString sql)
    {
        List<string> rows = [];
        await api.WithDbAsync(async db => rows = await db.Database.SqlQuery<string>(sql).ToListAsync());
        return rows;
    }

    [MySqlFact]
    public async Task Existing_offers_keep_their_meaning_and_a_rollback_closes_open_transfers()
    {
        var api = new ApiFactory();
        try
        {
            Task Migrate(string? target) => api.WithDbAsync(db => db.GetService<IMigrator>().MigrateAsync(target));
            string previous = null!;
            await api.WithDbAsync(db =>
            {
                var all = db.Database.GetMigrations().ToList();
                previous = all[all.FindIndex(m => m.EndsWith("AddOwnershipOfferKind")) - 1];
                return Task.CompletedTask;
            });
            await Migrate(previous);
            await api.WithDbAsync(async db =>
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO `User` (`Id`, `Name`, `Surname`, `Username`, `Email`, `PasswordHash`, `Role`, `CreatedAt`, `isEmailVerified`)
                    VALUES (1, 'Ana', 'Anic', 'ana', 'ana@example.test', 'x', 'User', UTC_TIMESTAMP(), 1), (2, 'Mina', 'Minic', 'mina', 'mina@example.test', 'x', 'User', UTC_TIMESTAMP(), 1)
                    """);
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO `Organisation` (`Id`, `OrganisationName`, `OrganisationDescription`, `OrganisationLogo`, `OwnerId`, `Visibility`, `Status`, `SubscriptionType`, `CreatedAt`)
                    VALUES (1, 'Tours', 'About', '', 1, 'Public', 'Active', 'Free', UTC_TIMESTAMP()), (2, 'Walks', 'About', '', 1, 'Public', 'Active', 'Free', UTC_TIMESTAMP())
                    """);
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO `OwnershipOffer` (`OrganisationId`, `CandidateId`, `IsChosenByOwner`, `Status`, `CreatedAt`, `ExpiresAt`)
                    VALUES (1, 2, 0, 'Declined', UTC_TIMESTAMP(), UTC_TIMESTAMP()), (1, 2, 1, 'Pending', UTC_TIMESTAMP(), UTC_TIMESTAMP())
                    """);
            });

            await Migrate(null);
            Assert.Equal(["Declined OwnerLeft", "Pending OwnerLeft"], await Read(api, $"SELECT CONCAT(`Status`, ' ', `Kind`) AS `Value` FROM `OwnershipOffer` ORDER BY `Id`"));

            await api.WithDbAsync(db => db.Database.ExecuteSqlAsync($"""
                INSERT INTO `OwnershipOffer` (`OrganisationId`, `CandidateId`, `IsChosenByOwner`, `Kind`, `Status`, `CreatedAt`, `ExpiresAt`)
                VALUES (2, 2, 1, 'Transfer', 'Pending', UTC_TIMESTAMP(), UTC_TIMESTAMP())
                """));
            await Migrate(previous);
            Assert.Equal(["Declined", "Pending", "Cancelled"], await Read(api, $"SELECT `Status` AS `Value` FROM `OwnershipOffer` ORDER BY `Id`"));
            Assert.Single(await Read(api, $"SELECT `Status` AS `Value` FROM `OwnershipOffer` WHERE `ClosedAt` IS NOT NULL"));

            await Migrate(null); // And it can be applied again.
        }
        finally
        {
            await ((IAsyncLifetime)api).DisposeAsync();
        }
    }
}
