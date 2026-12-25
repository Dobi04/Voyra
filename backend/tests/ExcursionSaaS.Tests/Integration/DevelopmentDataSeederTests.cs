using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;

namespace ExcursionSaaS.Tests.Integration;

[Collection(ApiCollection.Name)]
public class DevelopmentDataSeederTests(ApiFactory api)
{
    private async Task Seed(string? password)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>().SeedAsync(password);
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
            Assert.Equal(4, users.Count);
            Assert.Equal(Enum.GetValues<Roles>().Order(), users.Select(u => u.Role).Distinct().Order());

            var organisations = await db.Organisations.Include(o => o.Members)
                .Where(o => o.Owner.Role == Roles.User && o.Owner.Username == DevelopmentDataSeeder.OwnerUsername).ToListAsync();
            Assert.Equal(3, organisations.Count);
            Assert.Equal(Enum.GetValues<OrganisationMemberRole>().Order(),
                organisations.SelectMany(o => o.Members).Select(m => m.Role).Distinct().Order());
        });

        var client = api.CreateApiClient();
        foreach (var username in new[] { DevelopmentDataSeeder.AdminUsername, DevelopmentDataSeeder.OwnerUsername, DevelopmentDataSeeder.UserUsername, DevelopmentDataSeeder.DriverUsername })
            Assert.Equal(HttpStatusCode.OK,
                (await client.PostAsJsonAsync("/api/Auth/login", new { username, password = "seed-password" })).StatusCode);
    }
}
