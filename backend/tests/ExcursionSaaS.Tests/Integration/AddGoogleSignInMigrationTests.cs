using ExcursionSaaS.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Net;
using System.Net.Http.Json;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Uses its own database, because it moves the schema back to the previous migration.</summary>
public class AddGoogleSignInMigrationTests
{
    private const string Previous = "AddTwoFactorAuthentication";

    private static Task Migrate(ApiFactory api, string? target) => api.WithDbAsync(db => db.GetService<IMigrator>().MigrateAsync(target));

    private static Task Execute(ApiFactory api, FormattableString sql) => api.WithDbAsync(db => db.Database.ExecuteSqlAsync(sql));

    private static async Task<List<T>> Read<T>(ApiFactory api, FormattableString sql)
    {
        List<T> rows = [];
        await api.WithDbAsync(async db => rows = await db.Database.SqlQuery<T>(sql).ToListAsync());
        return rows;
    }

    [MySqlFact]
    public async Task Existing_accounts_stay_and_a_rollback_never_invents_a_password()
    {
        var api = new ApiFactory();
        try
        {
            await Migrate(api, Previous);
            var hash = new PasswordHasher().Hash("password1");
            await Execute(api, $"""
                INSERT INTO `User` (`Id`, `Name`, `Surname`, `Username`, `Email`, `PasswordHash`, `Role`, `CreatedAt`, `isEmailVerified`)
                VALUES (1, 'Ana', 'Anic', 'existing', 'existing@example.test', {hash}, 'User', UTC_TIMESTAMP(), 1),
                       (2, 'Mina', 'Minic', 'second', 'second@example.test', {hash}, 'Admin', UTC_TIMESTAMP(), 1)
                """);

            await Migrate(api, null);

            Assert.Equal([hash, hash], await Read<string>(api, $"SELECT `PasswordHash` AS `Value` FROM `User`"));
            Assert.Equal(HttpStatusCode.OK, (await api.CreateApiClient().PostAsJsonAsync("/api/Auth/login", new { username = "existing", password = "password1" })).StatusCode);

            // With an account that has no password, the rollback stops before it changes anything.
            await Execute(api, $"UPDATE `User` SET `PasswordHash` = NULL, `GoogleSubject` = '123' WHERE `Id` = 1");
            var error = await Assert.ThrowsAnyAsync<Exception>(() => Migrate(api, Previous));
            Assert.Contains("accounts_without_a_password_exist", error.ToString());
            Assert.Equal(["123"], await Read<string>(api, $"SELECT `GoogleSubject` AS `Value` FROM `User` WHERE `PasswordHash` IS NULL"));
            Assert.Equal(2, Assert.Single(await Read<long>(api, $"""
                SELECT COUNT(*) AS `Value` FROM information_schema.tables
                WHERE table_schema = DATABASE() AND table_name IN ('UsedGoogleTicket', 'UserPasswordAttempt')
                """)));

            await Execute(api, $"UPDATE `User` SET `PasswordHash` = {hash} WHERE `Id` = 1");
            await Migrate(api, Previous);
            Assert.Equal([hash, hash], await Read<string>(api, $"SELECT `PasswordHash` AS `Value` FROM `User`"));
            Assert.Equal("NO", Assert.Single(await Read<string>(api, $"""
                SELECT IS_NULLABLE AS `Value` FROM information_schema.columns
                WHERE table_schema = DATABASE() AND table_name = 'User' AND column_name = 'PasswordHash'
                """)));

            await Migrate(api, null); // And it can be applied again.
        }
        finally
        {
            await ((IAsyncLifetime)api).DisposeAsync();
        }
    }
}
