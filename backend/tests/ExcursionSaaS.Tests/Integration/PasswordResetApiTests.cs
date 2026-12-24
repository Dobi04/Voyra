using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace ExcursionSaaS.Tests.Integration;

[Collection(ApiCollection.Name)]
public class PasswordResetApiTests(ApiFactory api)
{
    private const string OldPassword = "old-password";
    private const string NewPassword = "new-password";

    private async Task<(HttpClient Session, User User)> CreateUser()
    {
        var (client, user) = await api.SignInAsync(Roles.User);
        var hash = api.Services.CreateScope().ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(OldPassword);
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, hash)));
        return (client, user);
    }

    private static Task<HttpResponseMessage> Request(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/Auth/forgot-password", new { email });

    private static Task<HttpResponseMessage> Reset(HttpClient client, string email, string code, string newPassword = NewPassword) =>
        client.PostAsJsonAsync("/api/Auth/reset-password", new { email, code, newPassword });

    private static async Task<HttpStatusCode> Login(HttpClient client, User user, string password) =>
        (await client.PostAsJsonAsync("/api/Auth/login", new { username = user.Username, password })).StatusCode;

    // Emails are sent in the background, after the response.
    private async Task<string> WaitForEmail(string address, string expected)
    {
        for (var i = 0; i < 100; i++)
        {
            if (api.Email.LastBody.TryGetValue(address, out var body) && body.Contains(expected))
                return body;
            await Task.Delay(50);
        }
        throw new TimeoutException($"No email with '{expected}' arrived.");
    }

    private async Task<string> RequestCode(HttpClient client, User user)
    {
        (await Request(client, user.Email)).EnsureSuccessStatusCode();
        return Regex.Match(await WaitForEmail(user.Email, "Reset your password"), ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;
    }

    [MySqlFact]
    public async Task Full_flow_changes_the_password_once_and_ends_other_sessions()
    {
        var (session, user) = await CreateUser();
        var visitor = api.CreateApiClient();
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/api/Account")).StatusCode);

        var code = await RequestCode(visitor, user);
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/api/Account")).StatusCode);
        (await Reset(visitor, user.Email, code)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/Account")).StatusCode);
        Assert.Contains("\"username\":null", await session.GetStringAsync("/api/Auth/me"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(visitor, user.Email, code, "another-password")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await Login(visitor, user, OldPassword));
        Assert.Equal(HttpStatusCode.OK, await Login(visitor, user, NewPassword));
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/api/Account")).StatusCode);
        await WaitForEmail(user.Email, "Your password was changed");

        await api.WithDbAsync(async db =>
        {
            var entry = await db.AuditLogs.SingleAsync(a => a.UserId == user.Id && a.Action == AuditAction.PasswordReset);
            Assert.Equal(user.Username, entry.Username);
            var values = string.Concat(await db.AuditLogs.Select(a => a.OldValues + a.NewValues).ToListAsync());
            Assert.All(new[] { code, NewPassword, "$2a$" }, secret => Assert.DoesNotContain(secret, values));
        });
    }

    [MySqlFact]
    public async Task Unknown_and_known_emails_get_the_same_response()
    {
        var (_, user) = await CreateUser();
        var visitor = api.CreateApiClient();

        var known = await Request(visitor, user.Email);
        var unknown = await Request(visitor, "nobody@example.test");

        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(known.StatusCode, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        await WaitForEmail(user.Email, "Reset your password");
        Assert.False(api.Email.LastBody.ContainsKey("nobody@example.test"));
    }

    [MySqlFact]
    public async Task Simultaneous_first_requests_do_not_fail()
    {
        var (_, user) = await CreateUser();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Request(api.CreateApiClient(), user.Email)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        await api.WithDbAsync(async db => Assert.Equal(1, await db.UserCodes.CountAsync(c => c.UserId == user.Id)));
    }

    [MySqlFact]
    public async Task Simultaneous_guesses_cannot_exceed_the_attempt_limit()
    {
        var (_, user) = await CreateUser();
        var code = await RequestCode(api.CreateApiClient(), user);

        var guesses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Reset(api.CreateApiClient(), user.Email, "WRNG2345")));

        Assert.All(guesses, r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        await api.WithDbAsync(async db => Assert.Equal(5, (await db.UserCodes.SingleAsync(c => c.UserId == user.Id)).Attempts));
        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(api.CreateApiClient(), user.Email, code)).StatusCode);
    }

    [MySqlFact]
    public async Task One_code_changes_the_password_only_once_even_at_the_same_moment()
    {
        var (_, user) = await CreateUser();
        var code = await RequestCode(api.CreateApiClient(), user);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Reset(api.CreateApiClient(), user.Email, code)));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
    }

    [MySqlFact]
    public async Task A_code_does_not_work_for_another_user_or_with_a_short_password()
    {
        var (_, user) = await CreateUser();
        var (_, other) = await CreateUser();
        var client = api.CreateApiClient();
        var code = await RequestCode(client, user);

        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(client, other.Email, code)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(client, user.Email, code, "short")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Login(client, other, OldPassword));
    }
}
