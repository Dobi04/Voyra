using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using System.Net;
using System.Net.Http.Json;

namespace ExcursionSaaS.Tests.Integration;

[Collection(ApiCollection.Name)]
public class DevelopmentDataSeederTests(ApiFactory api)
{
    private async Task Seed(string? password, string? mfaKey = null)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>().SeedAsync(password, mfaKey);
    }

    [MySqlTheory]
    [InlineData(null)]
    [InlineData("short")]
    public async Task Requires_a_password(string? password)
        => await Assert.ThrowsAsync<InvalidOperationException>(() => Seed(password));

    [MySqlFact]
    public async Task Seeds_every_role_once_and_accounts_can_log_in()
    {
        await Seed("seed-password");
        await Seed("seed-password");

        await api.WithDbAsync(async db =>
        {
            var users = await db.Users.Where(u => u.Username.StartsWith("seed-")).ToListAsync();
            Assert.Equal(10, users.Count);
            Assert.Equal(Enum.GetValues<Roles>().Order(), users.Select(u => u.Role).Distinct().Order());

            var organisations = await db.Organisations.Include(o => o.Members)
                .Where(o => o.Owner.Role == Roles.User && o.Owner.Username == DevelopmentDataSeeder.OwnerUsername).ToListAsync();
            Assert.Equal(3, organisations.Count);
            Assert.Equal(Enum.GetValues<OrganisationMemberRole>().Order(),
                organisations.SelectMany(o => o.Members).Select(m => m.Role).Distinct().Order());
        });

        var client = api.CreateApiClient();
        foreach (var username in new[]
        {
            DevelopmentDataSeeder.AdminUsername, DevelopmentDataSeeder.OwnerUsername, DevelopmentDataSeeder.UserUsername, DevelopmentDataSeeder.DriverUsername,
            DevelopmentDataSeeder.ManagerUsername, DevelopmentDataSeeder.ManagerWithoutMfaUsername, DevelopmentDataSeeder.OrganiserUsername, DevelopmentDataSeeder.GuideUsername,
            DevelopmentDataSeeder.AdminWithoutMfaUsername, DevelopmentDataSeeder.OwnerWithoutMfaUsername
        })
            Assert.Equal(HttpStatusCode.OK,
                (await client.PostAsJsonAsync("/api/Auth/login", new { username, password = "seed-password" })).StatusCode);
    }

    [MySqlTheory]
    [InlineData("not base32!")]
    [InlineData("GEZDGNBV")] // Too short.
    public async Task Refuses_an_invalid_mfa_key(string key)
        => await Assert.ThrowsAsync<InvalidOperationException>(() => Seed("seed-password", key));

    [MySqlFact]
    public async Task The_mfa_key_turns_mfa_on_also_when_it_is_added_later_and_leaves_accounts_without_it()
    {
        const string key = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        await Seed("seed-password");
        await Seed("seed-password", key);
        await Seed("seed-password", key);

        string[] protectedAccounts = [DevelopmentDataSeeder.AdminUsername, DevelopmentDataSeeder.ManagerUsername, DevelopmentDataSeeder.OwnerUsername];
        await api.WithDbAsync(async db => Assert.Equal(protectedAccounts,
            await db.Users.Where(u => u.Username.StartsWith("seed-") && u.MfaEnabledAt != null).Select(u => u.Username).Order().ToListAsync()));

        foreach (var username in protectedAccounts)
        {
            var browser = new Browser(api);
            var login = await browser.Post("/api/Auth/login", new { username, password = "seed-password" });
            Assert.Contains("\"mfaRequired\":true", await login.Content.ReadAsStringAsync());
            var code = new Totp(Base32Encoding.ToBytes(key)).ComputeTotp();
            Assert.Equal(HttpStatusCode.OK, (await browser.Post("/api/Auth/login/mfa", new { code })).StatusCode);
            Assert.Contains("\"mfaSetupRequired\":false", await (await browser.Get("/api/Auth/me")).Content.ReadAsStringAsync());
        }

        foreach (var username in new[] { DevelopmentDataSeeder.AdminWithoutMfaUsername, DevelopmentDataSeeder.OwnerWithoutMfaUsername })
        {
            var browser = new Browser(api);
            await browser.Post("/api/Auth/login", new { username, password = "seed-password" });
            Assert.Contains("\"mfaSetupRequired\":true", await (await browser.Get("/api/Auth/me")).Content.ReadAsStringAsync());
        }
    }

    [MySqlFact]
    public async Task A_recreated_organisation_has_every_role_and_a_duplicate_does_no_harm()
    {
        await Seed("seed-password");
        await api.WithDbAsync(db => db.Organisations.Where(o => o.OrganisationName == DevelopmentDataSeeder.FreeOrganisationName).ExecuteDeleteAsync());
        await Seed("seed-password");

        await api.WithDbAsync(async db =>
        {
            var organisation = await db.Organisations.Include(o => o.Members).SingleAsync(o => o.OrganisationName == DevelopmentDataSeeder.FreeOrganisationName);
            Assert.Equal(Enum.GetValues<OrganisationMemberRole>().Order(), organisation.Members.Select(m => m.Role).Distinct().Order());

            // As after transferring the organisation away, restarting, and getting it back.
            db.Organisations.Add(new Organisation { OrganisationName = organisation.OrganisationName, OrganisationDescription = "Copy", OwnerId = organisation.OwnerId });
            await db.Users.Where(u => u.Username == DevelopmentDataSeeder.GuideUsername).ExecuteDeleteAsync();
            await db.SaveChangesAsync();
        });
        await Seed("seed-password");
        await api.WithDbAsync(db => db.Organisations.Where(o => o.OrganisationName == DevelopmentDataSeeder.FreeOrganisationName).ExecuteDeleteAsync());
    }

    [MySqlFact]
    public async Task An_older_database_gets_the_new_accounts_but_a_removed_member_does_not_come_back()
    {
        await Seed("seed-password");
        await api.WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Username == DevelopmentDataSeeder.OrganiserUsername).ExecuteDeleteAsync(); // As before this role existed.
            await db.OrganisationMembers.Where(m => m.Member.Username == DevelopmentDataSeeder.GuideUsername).ExecuteDeleteAsync();
        });

        await Seed("seed-password");

        await api.WithDbAsync(async db =>
        {
            Assert.Equal(OrganisationMemberRole.Organiser,
                (await db.OrganisationMembers.SingleAsync(m => m.Member.Username == DevelopmentDataSeeder.OrganiserUsername)).Role);
            Assert.False(await db.OrganisationMembers.AnyAsync(m => m.Member.Username == DevelopmentDataSeeder.GuideUsername));
            // So that the other tests find every role again.
            await db.Users.Where(u => u.Username == DevelopmentDataSeeder.GuideUsername).ExecuteDeleteAsync();
        });
    }
}
