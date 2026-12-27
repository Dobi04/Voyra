using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ExcursionSaaS.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AccountApiTests(ApiFactory api)
{
    private const string Url = "/api/Account";

    [MySqlFact]
    public async Task Visitors_are_refused()
    {
        var visitor = api.CreateApiClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PutAsJsonAsync(Url, new { name = "A", surname = "B" })).StatusCode);
    }

    [MySqlTheory]
    [InlineData(Roles.User)]
    [InlineData(Roles.Admin)]
    public async Task Every_role_sees_its_own_account_without_secrets(Roles role)
    {
        var (client, user) = await api.SignInAsync(role);

        var body = await client.GetStringAsync(Url);
        var account = JsonSerializer.Deserialize<JsonElement>(body);

        Assert.Equal(user.Username, account.GetProperty("username").GetString());
        Assert.Equal(user.Email, account.GetProperty("email").GetString());
        Assert.Equal(role.ToString(), account.GetProperty("role").GetString());
        Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(user.PasswordHash!, body);
        Assert.DoesNotContain("googleSubject", body, StringComparison.OrdinalIgnoreCase);
    }

    [MySqlFact]
    public async Task Update_ignores_protected_fields_and_other_users()
    {
        var (client, user) = await api.SignInAsync(Roles.User);
        var (_, other) = await api.SignInAsync(Roles.User);

        var response = await client.PutAsJsonAsync($"{Url}?id={other.Id}&userId={other.Id}", new
        {
            name = "Mina", surname = "Minic",
            id = other.Id, userId = other.Id, username = "stolen", email = "stolen@example.test", role = "Admin", passwordHash = "stolen"
        });

        response.EnsureSuccessStatusCode();
        await api.WithDbAsync(async db =>
        {
            var saved = await db.Users.SingleAsync(u => u.Id == user.Id);
            Assert.Equal(("Mina", "Minic"), (saved.Name, saved.Surname));
            Assert.Equal((user.Username, user.Email, user.Role, user.PasswordHash), (saved.Username, saved.Email, saved.Role, saved.PasswordHash));
            Assert.Equal(other.Name, (await db.Users.SingleAsync(u => u.Id == other.Id)).Name);

            var entry = await db.AuditLogs.SingleAsync(a =>
                a.EntityName == "User" && a.EntityId == user.Id.ToString() && a.Action == AuditAction.Update);
            Assert.Equal(user.Id, entry.UserId);
            Assert.Contains("Mina", entry.NewValues);
        });
    }

    [MySqlTheory]
    [InlineData("", "Minic")]
    [InlineData("   ", "Minic")]
    [InlineData("Mina", null)]
    public async Task Update_requires_both_names(string? name, string? surname)
    {
        var (client, _) = await api.SignInAsync(Roles.User);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url, new { name, surname })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url, new { name = new string('x', 101), surname = "Minic" })).StatusCode);
    }

    [MySqlFact]
    public async Task Session_of_a_deleted_account_is_refused()
    {
        var (client, user) = await api.SignInAsync(Roles.User);
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Url)).StatusCode);
    }
}
