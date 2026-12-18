using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExcursionSaaS.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AuthApiTests(ApiFactory api)
{
    private static string NewName() => $"u{Guid.NewGuid():N}"[..20];

    private static object Registration(string name) => new
    {
        name = "Ana", surname = "Anic", username = name, email = $"{name}@example.test", password = "password1"
    };

    private static async Task<string?> CurrentRole(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/Auth/me")).GetProperty("role").GetString();

    [MySqlFact]
    public async Task Full_flow_register_verify_logout_login()
    {
        var client = api.CreateApiClient();
        var name = NewName();

        (await client.PostAsJsonAsync("/api/Auth/register", Registration(name))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/Auth/login", new { username = name, password = "password1" })).StatusCode);

        var code = Regex.Match(api.Email.LastBody[$"{name}@example.test"], ">([0-9]{6})</strong>").Groups[1].Value;
        var verified = await client.PostAsJsonAsync("/api/Auth/verify-email", new { email = $"{name}@example.test", code });
        verified.EnsureSuccessStatusCode();
        Assert.Equal("User", await CurrentRole(client));

        await client.PostAsync("/api/Auth/logout", null);
        Assert.Null(await CurrentRole(client));

        var login = await client.PostAsJsonAsync("/api/Auth/login", new { username = name, password = "password1" });
        login.EnsureSuccessStatusCode();
        Assert.Equal("User", await CurrentRole(client));

        // The token travels only in a protected cookie, never in the body.
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Equal("", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());

        await api.WithDbAsync(async db =>
        {
            var actions = await db.AuditLogs.Where(a => a.Username == name).Select(a => a.Action).ToListAsync();
            Assert.Contains(AuditAction.LoginFailed, actions);
            Assert.Contains(AuditAction.Login, actions);
        });
    }

    [MySqlFact]
    public async Task Registration_validates_input()
    {
        var response = await api.CreateApiClient().PostAsJsonAsync("/api/Auth/register",
            new { name = "Ana", surname = "Anic", username = "ab", email = "not-an-email", password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [MySqlTheory]
    [InlineData("Admin")]
    [InlineData("admin")]
    [InlineData("0")]
    public async Task Users_cannot_make_themselves_admin(string requested)
    {
        foreach (var role in new[] { Roles.User, Roles.Owner })
        {
            var (client, user) = await api.SignInAsync(role);

            var response = await client.PostAsJsonAsync("/api/Auth/change-role", new { role = requested });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/AuditLog")).StatusCode);
            await api.WithDbAsync(async db => Assert.Equal(role, (await db.Users.SingleAsync(u => u.Id == user.Id)).Role));
        }
    }

    [MySqlFact]
    public async Task User_can_become_owner()
    {
        var (client, user) = await api.SignInAsync(Roles.User);

        (await client.PostAsJsonAsync("/api/Auth/change-role", new { role = "Owner" })).EnsureSuccessStatusCode();

        await api.WithDbAsync(async db => Assert.Equal(Roles.Owner, (await db.Users.SingleAsync(u => u.Id == user.Id)).Role));
    }

    [MySqlFact]
    public async Task Auth_endpoints_are_limited_to_ten_requests_per_minute()
    {
        var client = api.CreateApiClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
            statuses.Add((await client.PostAsJsonAsync("/api/Auth/login", new { username = "nobody", password = "password1" })).StatusCode);

        Assert.All(statuses[..10], s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[10]);
    }
}
