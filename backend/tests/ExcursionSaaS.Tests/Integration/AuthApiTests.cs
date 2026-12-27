using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Security;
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

    private async Task<string> WaitForCode(string email) =>
        Regex.Match(await api.Email.WaitForAsync(email, "</strong>"), ">([0-9]{6})</strong>").Groups[1].Value;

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

        var code = await WaitForCode($"{name}@example.test");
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
    public async Task Registration_gives_the_same_answer_when_the_email_cannot_be_sent()
    {
        var name = NewName();
        var email = $"{name}@example.test";
        var (_, existing) = await api.SignInAsync(Roles.User);
        var client = api.CreateApiClient();
        api.Email.Failing[email] = 0;

        var first = await client.PostAsJsonAsync("/api/Auth/register", Registration(name));
        await api.Email.WaitForFailureAsync(email);
        var repeated = await client.PostAsJsonAsync("/api/Auth/register", Registration(name));
        var taken = await client.PostAsJsonAsync("/api/Auth/register",
            new { name = "Ana", surname = "Anic", username = NewName(), email = existing.Email, password = "password1" });

        Assert.All(new[] { first, repeated, taken }, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var answer = await first.Content.ReadAsStringAsync();
        Assert.Equal(answer, await repeated.Content.ReadAsStringAsync());
        Assert.Equal(answer, await taken.Content.ReadAsStringAsync());

        // Once the mail server works again and the resend interval has passed, a new code completes the registration.
        api.Email.Failing.TryRemove(email, out _);
        await api.WithDbAsync(db => db.PendingUserRegistrations.Where(r => r.Email == email)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.LastCodeSentAt, DateTime.UtcNow.AddMinutes(-2))));
        (await client.PostAsJsonAsync("/api/Auth/resend-code", new { email })).EnsureSuccessStatusCode();
        var code = await WaitForCode(email);
        (await client.PostAsJsonAsync("/api/Auth/verify-email", new { email, code })).EnsureSuccessStatusCode();
        Assert.Equal("User", await CurrentRole(client));
    }

    /// <summary>
    /// A username is reported only when a real account has it. If one that waits for verification were reported too,
    /// registering it with someone's email and trying again would show whether that email has an account.
    /// </summary>
    [MySqlFact]
    public async Task Registration_reports_a_used_username_but_never_reveals_an_email()
    {
        var (_, existing) = await api.SignInAsync(Roles.User);
        async Task<(HttpStatusCode, string)> Register(string username, string email)
        {
            var response = await api.CreateApiClient().PostAsJsonAsync("/api/Auth/register",
                new { name = "Ana", surname = "Anic", username, email, password = "password1" });
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        var (status, body) = await Register(existing.Username.ToUpperInvariant(), $"{NewName()}@example.test");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("This username is already in use.", body);

        var (withUsedEmail, withNewEmail) = (NewName(), NewName());
        Assert.Equal(await Register(withUsedEmail, existing.Email), await Register(withNewEmail, $"{withNewEmail}@example.test"));
        Assert.Equal(await Register(withUsedEmail, $"{NewName()}@example.test"), await Register(withNewEmail, $"{NewName()}@example.test"));
    }

    [MySqlFact]
    public async Task Registration_validates_input()
    {
        var response = await api.CreateApiClient().PostAsJsonAsync("/api/Auth/register",
            new { name = "Ana", surname = "Anic", username = "ab", email = "not-an-email", password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [MySqlFact]
    public async Task No_endpoint_changes_the_account_role()
    {
        foreach (var role in new[] { Roles.User, Roles.Admin })
        {
            var (client, user) = await api.SignInAsync(role);

            foreach (var requested in new[] { "User", "Owner", "Admin" })
                Assert.Equal(HttpStatusCode.NotFound,
                    (await client.PostAsJsonAsync("/api/Auth/change-role", new { role = requested })).StatusCode);

            await api.WithDbAsync(async db => Assert.Equal(role, (await db.Users.SingleAsync(u => u.Id == user.Id)).Role));
        }
    }

    [MySqlFact]
    public async Task Accounts_without_a_verified_email_cannot_sign_in_or_create_an_organisation()
    {
        var name = NewName();
        await api.WithDbAsync(async db =>
        {
            db.Users.Add(new User
            {
                Name = "Ana", Surname = "Anic", Username = name, Email = $"{name}@example.test",
                PasswordHash = new PasswordHasher().Hash("password1"), isEmailVerified = false
            });
            await db.SaveChangesAsync();
        });
        var client = api.CreateApiClient();

        var login = await client.PostAsJsonAsync("/api/Auth/login", new { username = name, password = "password1" });

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Contains("not verified", await login.Content.ReadAsStringAsync());
        Assert.False(login.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/Organisation",
            new { organisationName = "Tours", organisationDescription = "About", visibility = "Public" })).StatusCode);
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
