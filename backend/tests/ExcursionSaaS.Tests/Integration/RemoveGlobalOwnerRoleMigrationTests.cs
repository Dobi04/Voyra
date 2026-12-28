using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Uses its own database, because it moves the schema back to the previous migration.</summary>
public class RemoveGlobalOwnerRoleMigrationTests
{
    private const string Previous = "AddPasswordReset", Current = "RemoveGlobalOwnerRole";
    private const int OwnerId = 1, OwnerWithoutOrganisationId = 2, AdminId = 3, UserId = 4;

    [MySqlFact]
    public async Task Owners_become_users_keep_organisations_and_sign_in_again()
    {
        var api = new ApiFactory();
        try
        {
            await Migrate(api, Previous);
            await AddExistingData(api);
            var oldSession = api.CreateApiClient();
            oldSession.DefaultRequestHeaders.Add("Cookie", $"authToken={OldOwnerToken(api, sessionVersion: 0)}");

            await Migrate(api, Current);

            Assert.Equal([(OwnerId, "User", 1), (OwnerWithoutOrganisationId, "User", 1), (AdminId, "Admin", 0), (UserId, "User", 0)], await Accounts(api));
            await api.WithDbAsync(async db =>
            {
                var organisation = await db.Organisations.Include(o => o.Members).SingleAsync(o => o.OwnerId == OwnerId);
                Assert.Equal("Owner", Assert.Single(organisation.Members).Role.ToString());
            });

            // The API needs the newest schema.
            await Migrate(api, null);

            // Only the session version refuses the old token: the same one with the current version works.
            var currentVersion = api.CreateApiClient();
            currentVersion.DefaultRequestHeaders.Add("Cookie", $"authToken={OldOwnerToken(api, sessionVersion: 1)}");
            Assert.Equal("User", await CurrentRole(currentVersion)); // From the database, not from the token.

            // The old token is refused as signed out. It must not fail with 500 on the unknown role.
            Assert.Null(await CurrentRole(oldSession));
            Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.GetAsync("/api/Organisation/owned")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await oldSession.DeleteAsync("/api/Organisation/1")).StatusCode);

            var client = api.CreateApiClient();
            (await client.PostAsJsonAsync("/api/Auth/login", new { username = "old-owner", password = "password1" })).EnsureSuccessStatusCode();
            Assert.Equal("User", await CurrentRole(client));
            await api.WithDbAsync(db => db.Users.Where(u => u.Id == OwnerId).ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaEnabledAt, DateTime.UtcNow)));
            Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/Organisation/owned")).GetArrayLength());

            await Migrate(api, Previous);

            // Only accounts that own an organisation get the role back, and an admin stays an admin.
            Assert.Equal([(OwnerId, "Owner", 2), (OwnerWithoutOrganisationId, "User", 1), (AdminId, "Admin", 0), (UserId, "User", 0)], await Accounts(api));
        }
        finally
        {
            await ((IAsyncLifetime)api).DisposeAsync();
        }
    }

    private static Task Migrate(ApiFactory api, string? target) =>
        api.WithDbAsync(db => db.GetService<IMigrator>().MigrateAsync(target));

    private static async Task<string?> CurrentRole(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/Auth/me")).GetProperty("role").GetString();

    // Plain SQL, because the current model has no Owner role.
    private static Task AddExistingData(ApiFactory api) => api.WithDbAsync(async db =>
    {
        var hash = new PasswordHasher().Hash("password1");
        foreach (var (id, username, role) in new[] { (OwnerId, "old-owner", "Owner"), (OwnerWithoutOrganisationId, "idle-owner", "Owner"), (AdminId, "admin", "Admin"), (UserId, "user", "User") })
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO `User` (`Id`, `Name`, `Surname`, `Username`, `Email`, `PasswordHash`, `Role`, `CreatedAt`, `isEmailVerified`)
                VALUES ({id}, 'Test', 'User', {username}, {username + "@example.test"}, {hash}, {role}, UTC_TIMESTAMP(), 1)
                """);
        foreach (var ownerId in new[] { OwnerId, AdminId })
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO `Organisation` (`Id`, `OrganisationName`, `OrganisationDescription`, `OrganisationLogo`, `OwnerId`, `Visibility`, `Status`, `SubscriptionType`, `CreatedAt`)
                VALUES ({ownerId}, 'Tours', 'About', '', {ownerId}, 'Public', 'Active', 'Free', UTC_TIMESTAMP())
                """);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO `OrganisationMember` (`OrganisationId`, `MemberId`, `Role`, `PaymentStatus`, `JoinedAt`)
                VALUES ({ownerId}, {ownerId}, 'Owner', 'Paid', UTC_TIMESTAMP())
                """);
        }
    });

    private static async Task<List<(int, string, int)>> Accounts(ApiFactory api)
    {
        var accounts = new List<(int, string, int)>();
        await api.WithDbAsync(async db =>
        {
            foreach (var row in await db.Database.SqlQuery<Account>($"SELECT `Id`, `Role`, `SessionVersion` FROM `User`").OrderBy(a => a.Id).ToListAsync())
                accounts.Add((row.Id, row.Role, row.SessionVersion));
        });
        return accounts;
    }

    private sealed record Account(int Id, string Role, int SessionVersion);

    // What the previous version put in the cookie of an Owner account.
    private static string OldOwnerToken(ApiFactory api, int sessionVersion)
    {
        var configuration = api.Services.GetRequiredService<IConfiguration>();
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuration["Jwt:Key"]!));
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken("tests", "tests",
        [
            new Claim(ClaimTypes.NameIdentifier, OwnerId.ToString()),
            new Claim(ClaimTypes.Name, "old-owner"),
            new Claim(ClaimTypes.Role, "Owner"),
            new Claim(ISessionValidator.VersionClaim, sessionVersion.ToString())
        ], expires: DateTime.UtcNow.AddMinutes(10), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256)));
    }
}
