using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using OtpNet;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Steps that the tests of Google sign-in share.</summary>
public abstract class GoogleTestBase(ApiFactory api)
{
    protected const string Password = "old-password";
    protected const string Auth = "/api/Auth/google";
    protected const string Account = "/api/Account/google";
    protected const string Mfa = "/api/Account/mfa";

    protected ApiFactory Api { get; } = api;

    protected static string NewName() => $"n{Guid.NewGuid():N}"[..20];

    #region Requests
    protected static async Task<string> AssertStatus(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
        return body;
    }

    protected static async Task<string> Start(Browser browser, string url = $"{Auth}/start", object? body = null) =>
        JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Post(url, body))).RootElement.GetProperty("url").GetString()!;

    /// <summary>Returns from Google like a browser: Strict cookies are not sent with a request that another site started.</summary>
    protected static async Task Return(Browser browser, string callback)
    {
        var strict = browser.Cookies.Where(c => c.Key != "googleFlow").ToList();
        foreach (var cookie in strict) browser.Cookies.Remove(cookie.Key);

        var response = await browser.Get(callback);

        foreach (var (name, value) in strict) browser.Cookies.TryAdd(name, value);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/auth/google", response.Headers.Location!.OriginalString);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    protected static async Task<JsonElement> Result(Browser browser) =>
        JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Get($"{Auth}/result"))).RootElement;

    protected static async Task AssertStep(string expected, Browser browser)
    {
        var result = await Result(browser);
        Assert.True(expected == result.GetProperty("step").GetString(), result.ToString());
    }

    protected static async Task AssertError(string expected, Browser browser)
    {
        var result = await Result(browser);
        Assert.Equal("Error", result.GetProperty("step").GetString());
        Assert.Contains(expected, result.GetProperty("message").GetString());
        Assert.DoesNotContain("authToken", browser.Cookies.Keys);
        Assert.DoesNotContain("mfaToken", browser.Cookies.Keys);
    }

    protected async Task<Browser> Google(GoogleProfile profile, Browser? browser = null, Action<SecurityTokenDescriptor>? change = null)
    {
        browser ??= new Browser(Api);
        await Return(browser, Api.Google.Approve(await Start(browser), profile, change));
        return browser;
    }

    protected static object Registration(string username) => new { name = "Ana", surname = "Anic", username };
    #endregion

    #region Accounts
    protected async Task<(User User, Browser Browser, GoogleProfile Profile)> CreatePasswordless()
    {
        var profile = GoogleProfile.New();
        var browser = await Google(profile);
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/register", Registration(NewName())));
        return (await Query(db => db.Users.SingleAsync(u => u.GoogleSubject == profile.Subject)), browser, profile);
    }

    protected async Task<User> CreateWithPassword(Action<User>? change = null)
    {
        using var scope = Api.Services.CreateScope();
        var name = NewName();
        var user = new User
        {
            Name = "Test", Surname = "User", Username = name, Email = $"{name}@example.test", isEmailVerified = true,
            PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(Password)
        };
        change?.Invoke(user);
        await Api.WithDbAsync(async db => { db.Users.Add(user); await db.SaveChangesAsync(); });
        return user;
    }

    protected static Task<HttpResponseMessage> Login(Browser browser, User user, string password = Password) =>
        browser.Post("/api/Auth/login", new { username = user.Username, password });

    protected async Task<Browser> SignIn(User user)
    {
        var browser = new Browser(Api);
        await AssertStatus(HttpStatusCode.OK, Login(browser, user));
        return browser;
    }

    /// <summary>Turns MFA on for an account with a password. Returns the key of the app and the recovery codes.</summary>
    protected async Task<(string Secret, List<string> Codes)> TurnMfaOn(User user, Browser browser)
    {
        var emailCode = await RequestCode(browser, user, $"{Mfa}/setup/email-code", "start setting up two-factor");
        return await FinishSetup(user, browser, new { password = Password, code = emailCode });
    }

    protected async Task<(string Secret, List<string> Codes)> FinishSetup(User user, Browser browser, object confirmation)
    {
        var setup = JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/setup", confirmation))).RootElement;
        var secret = setup.GetProperty("manualKey").GetString()!;
        var confirmed = JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/confirm", new { code = AppCode(secret) }))).RootElement;
        await AllowNextCode(user);
        return (secret, confirmed.GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToList());
    }

    protected static string AppCode(string secret) => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp();

    protected Task AllowNextCode(User user) => Api.WithDbAsync(db =>
        db.UserMfas.Where(m => m.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.LastUsedStep, 0)));

    protected Task<string> RequestCode(Browser browser, User user, string url, string expected) => RequestCode(browser, user, url, null, expected);

    protected async Task<string> RequestCode(Browser browser, User user, string url, object? body, string expected)
    {
        await AssertStatus(HttpStatusCode.OK, browser.Post(url, body));
        return Regex.Match(await Api.Email.WaitForAsync(user.Email, expected), ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;
    }

    /// <summary>Confirms one action of an account without a password. The proof is then in the cookies.</summary>
    protected async Task Confirm(Browser browser, GoogleProfile profile, string action)
    {
        await Return(browser, Api.Google.Approve(await Start(browser, $"{Account}/confirm", new { action }), profile));
        await AssertStep("Confirmed", browser);
    }

    protected async Task<Browser> StartConnecting(Browser browser, GoogleProfile profile)
    {
        await Return(browser, Api.Google.Approve(await Start(browser, $"{Account}/connect/start"), profile));
        return browser;
    }
    #endregion

    #region Organisations
    protected async Task<(User User, Browser Browser)> SignInNew(bool hasMfa = false, Roles role = Roles.User)
    {
        var (client, user) = await Api.SignInAsync(role);
        if (hasMfa) await SetMfa(user, true);
        var browser = new Browser(Api);
        browser.Cookies["authToken"] = client.DefaultRequestHeaders.GetValues("Cookie").Single()["authToken=".Length..];
        return (user, browser);
    }

    protected Task SetMfa(User user, bool isOn) => Api.WithDbAsync(db =>
        db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaEnabledAt, isOn ? DateTime.UtcNow : null)));

    protected async Task<int> CreateOrganisation(User owner, string visibility = "Public", params (User User, OrganisationMemberRole Role)[] members)
    {
        var organisation = new Organisation
        {
            OrganisationName = "Tours", OrganisationDescription = "About", OwnerId = owner.Id, Type = "Hiking",
            Visibility = Enum.Parse<OrganisationVisibility>(visibility), SubscriptionType = OrganisationSubscriptionType.Paid, MonthlyPrice = 10,
            Members = [new OrganisationMember { MemberId = owner.Id, Role = OrganisationMemberRole.Owner }]
        };
        foreach (var (user, role) in members)
            organisation.Members.Add(new OrganisationMember { MemberId = user.Id, Role = role });
        await Api.WithDbAsync(async db => { db.Organisations.Add(organisation); await db.SaveChangesAsync(); });
        return organisation.Id;
    }

    protected Task<OrganisationMemberRole> RoleOf(int id, User user) =>
        Query(db => db.OrganisationMembers.Where(m => m.OrganisationId == id && m.MemberId == user.Id).Select(m => m.Role).SingleAsync());
    #endregion

    #region Database
    protected async Task<T> Query<T>(Func<AppDbContext, Task<T>> query)
    {
        T result = default!;
        await Api.WithDbAsync(async db => result = await query(db));
        return result;
    }

    protected Task<User> Reload(User user) => Query(db => db.Users.SingleAsync(u => u.Id == user.Id));

    protected Task<List<AuditLog>> GetAudit(User user, AuditAction action) =>
        Query(db => db.AuditLogs.Where(a => a.UserId == user.Id && a.Action == action).OrderBy(a => a.Id).ToListAsync());
    #endregion
}
