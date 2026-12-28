using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExcursionSaaS.Tests.Integration;

[Collection(ApiCollection.Name)]
public class MfaApiTests(ApiFactory api)
{
    #region Helpers
    private const string Password = "old-password";
    private const string Mfa = "/api/Account/mfa";

    private sealed record Account(User User, Browser Browser, string Secret, List<string> RecoveryCodes);

    private async Task<User> CreateUser(Roles role = Roles.User)
    {
        var (client, user) = await api.SignInAsync(role, hasMfa: false);
        client.Dispose();
        using var scope = api.Services.CreateScope();
        var hash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(Password);
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, hash)));
        return user;
    }

    private static Task<HttpResponseMessage> Login(Browser browser, User user, string password = Password) =>
        browser.Post("/api/Auth/login", new { username = user.Username, password });

    private static Task<HttpResponseMessage> SecondStep(Browser browser, string code) =>
        browser.Post("/api/Auth/login/mfa", new { code });

    private async Task<Browser> SignIn(User user)
    {
        var browser = new Browser(api);
        (await Login(browser, user)).EnsureSuccessStatusCode();
        return browser;
    }

    private async Task<string> RequestEmailCode(Browser browser, User user)
    {
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/setup/email-code"));
        var body = await api.Email.WaitForAsync(user.Email, "start setting up two-factor");
        return Regex.Match(body, ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;
    }

    private static async Task<string> ReadSecret(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var setup = await response.Content.ReadFromJsonAsync<JsonElement>();
        var secret = setup.GetProperty("manualKey").GetString()!;
        Assert.Contains($"secret={secret}&", setup.GetProperty("uri").GetString());
        Assert.True(response.Headers.CacheControl!.NoStore);
        return secret;
    }

    private static async Task<List<string>> ReadRecoveryCodes(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToList();
    }

    private static string AppCode(string secret, int stepOffset = 0) =>
        new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(DateTime.UtcNow.AddSeconds(30 * stepOffset));

    private static string WrongCode(string secret)
    {
        var valid = Enumerable.Range(-2, 5).Select(offset => AppCode(secret, offset)).ToList();
        return Enumerable.Range(0, 10).Select(n => new string((char)('0' + n), 6)).First(code => !valid.Contains(code));
    }

    /// <summary>Lets the test use another app code now, instead of waiting 30 seconds for the next one.</summary>
    private Task AllowNextCode(User user) => api.WithDbAsync(db =>
        db.UserMfas.Where(m => m.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.LastUsedStep, 0)));

    private async Task<Account> CreateAccountWithMfa(Roles role = Roles.User)
    {
        var user = await CreateUser(role);
        var browser = await SignIn(user);
        var emailCode = await RequestEmailCode(browser, user);
        var secret = await ReadSecret(await browser.Post($"{Mfa}/setup", new { password = Password, code = emailCode }));
        var codes = await ReadRecoveryCodes(await browser.Post($"{Mfa}/confirm", new { code = AppCode(secret) }));
        await AllowNextCode(user);
        return new Account(user, browser, secret, codes);
    }

    private static async Task<string> AssertStatus(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
        return body;
    }

    private async Task<T> Query<T>(Func<AppDbContext, Task<T>> query)
    {
        T result = default!;
        await api.WithDbAsync(async db => result = await query(db));
        return result;
    }

    private Task<DateTime?> GetEnabledAt(User user) =>
        Query(db => db.Users.Where(u => u.Id == user.Id).Select(u => u.MfaEnabledAt).SingleAsync());

    private Task<List<AuditLog>> GetAudit(User user, AuditAction action) =>
        Query(db => db.AuditLogs.Where(a => a.UserId == user.Id && a.Action == action).OrderBy(a => a.Id).ToListAsync());
    #endregion

    #region Whole Flow
    [MySqlFact]
    public async Task Whole_flow_from_setup_to_turning_off()
    {
        var user = await CreateUser();
        var browser = await SignIn(user);
        var otherSession = await SignIn(user);

        // Setup. Nothing changes for the login until the first valid code.
        var emailCode = await RequestEmailCode(browser, user);
        var secret = await ReadSecret(await browser.Post($"{Mfa}/setup", new { password = Password, code = emailCode }));
        Assert.Null(await GetEnabledAt(user));
        Assert.Contains("\"mfaRequired\":false", await AssertStatus(HttpStatusCode.OK, Login(new Browser(api), user)));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/confirm", new { code = WrongCode(secret) }));
        Assert.Null(await GetEnabledAt(user));

        var setupCode = AppCode(secret);
        var codes = await ReadRecoveryCodes(await browser.Post($"{Mfa}/confirm", new { code = setupCode }));
        Assert.Equal(10, codes.Distinct().Count());
        Assert.InRange((await GetEnabledAt(user))!.Value, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        await AssertStatus(HttpStatusCode.Unauthorized, otherSession.Get("/api/Account"));
        await api.Email.WaitForAsync(user.Email, "Two-factor authentication is on");

        // Login in two steps. The code that finished the setup has been used.
        var visitor = new Browser(api);
        await AssertStatus(HttpStatusCode.OK, Login(visitor, user));
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(visitor, setupCode));
        await AllowNextCode(user);
        await AssertStatus(HttpStatusCode.OK, SecondStep(visitor, AppCode(secret)));
        await AssertStatus(HttpStatusCode.OK, visitor.Get("/api/Account"));

        // Replacing the app. The old one works until the new one is confirmed.
        await AllowNextCode(user);
        var newSecret = await ReadSecret(await browser.Post($"{Mfa}/replace", new { password = Password, code = AppCode(secret) }));
        await AllowNextCode(user);
        var duringReplacement = new Browser(api);
        await Login(duringReplacement, user);
        await AssertStatus(HttpStatusCode.OK, SecondStep(duringReplacement, AppCode(secret)));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/confirm", new { code = AppCode(secret) }));
        Assert.Empty(await ReadRecoveryCodes(await browser.Post($"{Mfa}/confirm", new { code = AppCode(newSecret) })));
        await api.Email.WaitForAsync(user.Email, "Your authenticator app was replaced");
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.Get("/api/Account"));

        await AllowNextCode(user);
        await Login(visitor, user);
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(visitor, AppCode(secret)));
        await AssertStatus(HttpStatusCode.OK, SecondStep(visitor, codes[0])); // Recovery codes survive a replacement.

        // New recovery codes replace the old ones.
        var newCodes = await ReadRecoveryCodes(await browser.Post($"{Mfa}/recovery-codes", new { password = Password, code = AppCode(newSecret) }));
        await api.Email.WaitForAsync(user.Email, "You have new recovery codes");
        await Login(visitor, user);
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(visitor, codes[1]));
        await AssertStatus(HttpStatusCode.OK, SecondStep(visitor, newCodes[0].ToLowerInvariant().Replace("-", " ")));

        // Turning it off returns the account to one step, and leaves no secrets behind.
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/disable", new { password = Password, code = newCodes[1] }));
        await api.Email.WaitForAsync(user.Email, "Two-factor authentication is off");
        Assert.Null(await GetEnabledAt(user));
        Assert.Equal(0, await Query(db => db.UserMfas.CountAsync(m => m.UserId == user.Id)));
        Assert.Equal(0, await Query(db => db.MfaRecoveryCodes.CountAsync(c => c.UserId == user.Id)));
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        Assert.Contains("\"mfaRequired\":false", await AssertStatus(HttpStatusCode.OK, Login(new Browser(api), user)));

        foreach (var action in new[] { AuditAction.MfaEnabled, AuditAction.MfaAppReplaced, AuditAction.MfaRecoveryCodesCreated, AuditAction.MfaDisabled })
            Assert.Single(await GetAudit(user, action));
    }

    [MySqlFact]
    public async Task Status_shows_the_state_without_secrets()
    {
        var account = await CreateAccountWithMfa();
        var body = await AssertStatus(HttpStatusCode.OK, account.Browser.Get(Mfa));
        Assert.Contains("\"recoveryCodesLeft\":10", body);
        Assert.Contains("\"isRequired\":false", body);
        Assert.EndsWith("Z", JsonDocument.Parse(body).RootElement.GetProperty("enabledAt").GetString());
        Assert.DoesNotContain(account.Secret, body);
    }
    #endregion

    #region Two-Step Login
    [MySqlFact]
    public async Task Login_without_mfa_works_as_before()
    {
        var user = await CreateUser();
        var browser = new Browser(api);

        var body = await AssertStatus(HttpStatusCode.OK, Login(browser, user));

        Assert.Contains($"\"username\":\"{user.Username}\"", body);
        Assert.Contains("\"token\":\"\"", body);
        Assert.Equal(["authToken"], browser.Cookies.Keys);
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        Assert.Null(Assert.Single(await GetAudit(user, AuditAction.Login)).NewValues);
    }

    [MySqlFact]
    public async Task A_correct_password_gives_no_session_and_is_not_recorded_as_a_login()
    {
        var account = await CreateAccountWithMfa();
        var loginsBefore = (await GetAudit(account.User, AuditAction.Login)).Count;
        var browser = new Browser(api);

        var body = await AssertStatus(HttpStatusCode.OK, Login(browser, account.User));

        Assert.Contains("\"mfaRequired\":true", body);
        Assert.Contains("\"username\":\"\"", body);
        Assert.DoesNotContain(browser.Cookies["mfaToken"], body);
        Assert.Equal(["mfaToken"], browser.Cookies.Keys);
        var cookie = Assert.Single(browser.LastSetCookies).ToLowerInvariant();
        foreach (var attribute in new[] { "httponly", "secure", "samesite=strict", "path=/api/auth" })
            Assert.Contains(attribute, cookie);
        Assert.Equal(loginsBefore, (await GetAudit(account.User, AuditAction.Login)).Count);

        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser, WrongCode(account.Secret)));
        Assert.Contains("WrongCode", Assert.Single(await GetAudit(account.User, AuditAction.MfaFailed)).NewValues);
        await AssertStatus(HttpStatusCode.OK, SecondStep(browser, account.RecoveryCodes[0]));
        Assert.Equal(["authToken"], browser.Cookies.Keys);
        Assert.Contains("RecoveryCode", (await GetAudit(account.User, AuditAction.Login))[^1].NewValues);
    }

    public static TheoryData<string, string> ProtectedEndpoints => new()
    {
        { "GET", "/api/Account" }, { "PUT", "/api/Account" },
        { "GET", Mfa }, { "POST", $"{Mfa}/setup/email-code" }, { "POST", $"{Mfa}/setup" }, { "POST", $"{Mfa}/replace" },
        { "POST", $"{Mfa}/confirm" }, { "POST", $"{Mfa}/recovery-codes" }, { "POST", $"{Mfa}/disable" },
        { "POST", "/api/Account/google/connect/start" }, { "POST", "/api/Account/google/connect/email-code" }, { "POST", "/api/Account/google/connect" },
        { "POST", "/api/Account/google/disconnect/email-code" }, { "POST", "/api/Account/google/disconnect" }, { "POST", "/api/Account/google/confirm" },
        { "GET", "/api/Admin/accounts-without-mfa" }, { "GET", "/api/AuditLog" }, { "GET", "/api/AuditLog/entity/User/1" },
        { "GET", "/api/Organisation/joined" }, { "GET", "/api/Organisation/owned" }, { "GET", "/api/Organisation/1/members" },
        { "POST", "/api/Organisation" }, { "POST", "/api/Organisation/logo" },
        { "PUT", "/api/Organisation/1" }, { "DELETE", "/api/Organisation/1" },
        { "POST", "/api/Organisation/1/join" }, { "DELETE", "/api/Organisation/1/leave" },
        { "DELETE", "/api/Organisation/1/members/1" }, { "POST", "/api/Organisation/1/promote/1" },
        { "GET", "/api/Organisation/1/assignable-roles" }, { "PUT", "/api/Organisation/1/members/1/role" },
        { "GET", "/api/Organisation/offers" }, { "POST", "/api/Organisation/offers/1/accept" }, { "POST", "/api/Organisation/offers/1/decline" },
        { "POST", "/api/Organisation/offers/1/withdraw" },
        { "GET", "/api/Account/deletion" }, { "POST", "/api/Account/deletion/email-code" }, { "POST", "/api/Account/deletion" }
    };

    [MySqlFact]
    public async Task The_temporary_token_opens_no_protected_endpoint()
    {
        var account = await CreateAccountWithMfa(Roles.Admin);
        var browser = new Browser(api);
        await Login(browser, account.User);
        var token = browser.Cookies["mfaToken"];

        var asSession = new Browser(api);
        asSession.Cookies["authToken"] = token;
        foreach (var row in ProtectedEndpoints)
        {
            var (method, url) = (new HttpMethod((string)row[0]), (string)row[1]);
            object? Body() => method == HttpMethod.Get ? null
                : url.EndsWith("/logo") ? new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "logo.png" } }
                : new { };
            await AssertStatus(HttpStatusCode.Unauthorized, browser.Copy().Send(method, url, Body()));
            await AssertStatus(HttpStatusCode.Unauthorized, asSession.Copy().Send(method, url, Body()));
            await AssertStatus(HttpStatusCode.Unauthorized, new Browser(api).Send(method, url, Body(), bearer: token));
        }
        Assert.Contains("\"username\":null", await AssertStatus(HttpStatusCode.OK, asSession.Get("/api/Auth/me")));
    }

    [MySqlFact]
    public void The_list_of_protected_endpoints_is_complete()
    {
        var endpoints = api.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
            .Count(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>() != null
                && e.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() == null);
        Assert.Equal(endpoints, ProtectedEndpoints.Count());
    }

    [MySqlFact]
    public async Task The_second_step_refuses_a_missing_wrong_or_outdated_token()
    {
        var account = await CreateAccountWithMfa();
        var code = account.RecoveryCodes[0];

        await AssertStatus(HttpStatusCode.Unauthorized, SecondStep(new Browser(api), code));

        var withSession = new Browser(api); // A session is not proof of the first step.
        withSession.Cookies["mfaToken"] = account.Browser.Cookies["authToken"];
        await AssertStatus(HttpStatusCode.Unauthorized, SecondStep(withSession, code));

        var browser = new Browser(api);
        await Login(browser, account.User);
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == account.User.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.SessionVersion, u => u.SessionVersion + 1)));
        await AssertStatus(HttpStatusCode.Unauthorized, SecondStep(browser, code));
        Assert.DoesNotContain("mfaToken", browser.Cookies.Keys);
        Assert.Equal(10, await Query(db => db.MfaRecoveryCodes.CountAsync(c => c.UserId == account.User.Id)));
    }

    [MySqlFact]
    public async Task The_second_step_refuses_used_expired_and_foreign_codes()
    {
        var account = await CreateAccountWithMfa();
        var other = await CreateAccountWithMfa();
        var browser = new Browser(api);
        await Login(browser, account.User);

        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser.Copy(), AppCode(account.Secret, -2)));
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser.Copy(), AppCode(other.Secret)));
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser.Copy(), other.RecoveryCodes[0]));

        var code = AppCode(account.Secret);
        await AssertStatus(HttpStatusCode.OK, SecondStep(browser.Copy(), code));
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser.Copy(), code));
        await AssertStatus(HttpStatusCode.OK, SecondStep(browser.Copy(), account.RecoveryCodes[0]));
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser.Copy(), account.RecoveryCodes[0]));

        await AssertStatus(HttpStatusCode.OK, Login(browser, other.User));
        await AssertStatus(HttpStatusCode.OK, SecondStep(browser, other.RecoveryCodes[0])); // Still unused.
    }

    [MySqlFact]
    public async Task The_second_step_never_accepts_a_code_from_email()
    {
        var account = await CreateAccountWithMfa();
        var browser = new Browser(api);
        await browser.Post("/api/Auth/forgot-password", new { email = account.User.Email });
        var body = await api.Email.WaitForAsync(account.User.Email, "Reset your password");
        var emailCode = Regex.Match(body, ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;

        await Login(browser, account.User);
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser, emailCode));
    }
    #endregion

    #region Limits and Simultaneous Requests
    [MySqlFact]
    public async Task Five_wrong_codes_block_the_account_and_a_new_login_does_not_help()
    {
        var account = await CreateAccountWithMfa();
        var browser = new Browser(api);
        await Login(browser, account.User);
        var wrong = WrongCode(account.Secret);

        for (var i = 0; i < 4; i++)
            await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser.Copy(), wrong));
        await AssertStatus(HttpStatusCode.OK, SecondStep(browser.Copy(), account.RecoveryCodes[0])); // Does not clear the count.
        await Login(browser, account.User);
        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser.Copy(), wrong));

        await Login(browser, account.User);
        await AssertStatus(HttpStatusCode.TooManyRequests, SecondStep(browser.Copy(), AppCode(account.Secret)));
        await AssertStatus(HttpStatusCode.TooManyRequests, SecondStep(browser.Copy(), account.RecoveryCodes[1]));
        // The limit is shared with the settings, or they would be a way around it.
        await AssertStatus(HttpStatusCode.TooManyRequests,
            account.Browser.Post($"{Mfa}/disable", new { password = Password, code = account.RecoveryCodes[1] }));
        Assert.Contains("LimitReached", (await GetAudit(account.User, AuditAction.MfaFailed))[^1].NewValues);

        await SetLastAttempt(account.User, TimeSpan.FromMinutes(14));
        await AssertStatus(HttpStatusCode.TooManyRequests, SecondStep(browser.Copy(), account.RecoveryCodes[1]));
        await SetLastAttempt(account.User, TimeSpan.FromMinutes(15));
        await AssertStatus(HttpStatusCode.OK, SecondStep(browser.Copy(), account.RecoveryCodes[1]));
    }

    [MySqlTheory]
    [InlineData("replace")]
    [InlineData("recovery-codes")]
    [InlineData("disable")]
    public async Task Wrong_passwords_count_towards_the_same_limit(string url)
    {
        var account = await CreateAccountWithMfa();
        var code = account.RecoveryCodes[0];

        for (var i = 0; i < 5; i++)
            await AssertStatus(HttpStatusCode.BadRequest, account.Browser.Post($"{Mfa}/{url}", new { password = "wrong-password", code }));

        await AssertStatus(HttpStatusCode.TooManyRequests, account.Browser.Post($"{Mfa}/{url}", new { password = Password, code }));
    }

    private Task SetLastAttempt(User user, TimeSpan ago)
    {
        var time = DateTime.UtcNow - ago;
        return api.WithDbAsync(db => db.UserMfas.Where(m => m.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.LastAttemptAt, time)));
    }

    [MySqlTheory]
    [InlineData(false)]
    [InlineData(true)] // The count is restarting at the same moment.
    public async Task Simultaneous_guesses_cannot_exceed_the_limit(bool afterOldAttempts)
    {
        var account = await CreateAccountWithMfa();
        if (afterOldAttempts)
        {
            await api.WithDbAsync(db => db.UserMfas.Where(m => m.UserId == account.User.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.FailedAttempts, 5)));
            await SetLastAttempt(account.User, TimeSpan.FromMinutes(20));
        }
        var browser = new Browser(api);
        await Login(browser, account.User);
        var wrong = WrongCode(account.Secret);

        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => SecondStep(browser.Copy(), wrong)));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
    }

    [MySqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_code_works_only_once_even_at_the_same_moment(bool useApp)
    {
        var account = await CreateAccountWithMfa();
        var browser = new Browser(api);
        await Login(browser, account.User);
        var code = useApp ? AppCode(account.Secret) : account.RecoveryCodes[0];

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SecondStep(browser.Copy(), code)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
    }

    [MySqlFact]
    public async Task Simultaneous_confirmations_create_one_set_of_recovery_codes()
    {
        var user = await CreateUser();
        var browser = await SignIn(user);
        var emailCode = await RequestEmailCode(browser, user);
        var secret = await ReadSecret(await browser.Post($"{Mfa}/setup", new { password = Password, code = emailCode }));

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => browser.Copy().Post($"{Mfa}/confirm", new { code = AppCode(secret) })));

        var codes = await ReadRecoveryCodes(Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(10, await Query(db => db.MfaRecoveryCodes.CountAsync(c => c.UserId == user.Id)));
        Assert.Single(await GetAudit(user, AuditAction.MfaEnabled));
        var visitor = new Browser(api);
        await Login(visitor, user);
        await AssertStatus(HttpStatusCode.OK, SecondStep(visitor, codes[9]));
    }
    #endregion

    #region Setup
    [MySqlFact]
    public async Task Setup_needs_the_password_and_the_right_email_code()
    {
        var user = await CreateUser();
        var other = await CreateUser();
        var browser = await SignIn(user);
        var otherBrowser = await SignIn(other);
        var code = await RequestEmailCode(browser, user);
        var otherCode = await RequestEmailCode(otherBrowser, other);

        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = "wrong-password", code }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code = "WRNG2345" }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code = otherCode }));
        await AssertStatus(HttpStatusCode.TooManyRequests, browser.Post($"{Mfa}/setup/email-code"));
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/setup", new { password = Password, code }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code })); // Used.
    }

    [MySqlFact]
    public async Task Setup_refuses_an_expired_email_code_and_limits_attempts()
    {
        var user = await CreateUser();
        var browser = await SignIn(user);
        var code = await RequestEmailCode(browser, user);

        await api.WithDbAsync(db => db.UserCodes.Where(c => c.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddSeconds(-1))));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code }));

        await api.WithDbAsync(db => db.UserCodes.Where(c => c.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddMinutes(5))));
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => browser.Copy().Post($"{Mfa}/setup", new { password = "wrong-password", code })));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code }));
    }

    [MySqlFact]
    public async Task Email_codes_work_only_for_their_own_purpose()
    {
        var user = await CreateUser();
        var browser = await SignIn(user);
        var setupCode = await RequestEmailCode(browser, user);
        await browser.Post("/api/Auth/forgot-password", new { email = user.Email });
        var body = await api.Email.WaitForAsync(user.Email, "Reset your password");
        var resetCode = Regex.Match(body, ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;

        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code = resetCode }));
        await AssertStatus(HttpStatusCode.BadRequest, new Browser(api).Post("/api/Auth/reset-password",
            new { email = user.Email, code = setupCode, newPassword = "new-password" }));
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/setup", new { password = Password, code = setupCode }));
    }

    [MySqlFact]
    public async Task An_unfinished_setup_expires_and_limits_wrong_codes()
    {
        var user = await CreateUser();
        var browser = await SignIn(user);
        var emailCode = await RequestEmailCode(browser, user);
        var secret = await ReadSecret(await browser.Post($"{Mfa}/setup", new { password = Password, code = emailCode }));

        await api.WithDbAsync(db => db.UserMfas.Where(m => m.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.PendingExpiresAt, DateTime.UtcNow.AddSeconds(-1))));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/confirm", new { code = AppCode(secret) }));

        await api.WithDbAsync(db => db.UserMfas.Where(m => m.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.PendingExpiresAt, DateTime.UtcNow.AddMinutes(5))));
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => browser.Copy().Post($"{Mfa}/confirm", new { code = WrongCode(secret) })));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/confirm", new { code = AppCode(secret) }));
        Assert.Null(await GetEnabledAt(user));
    }

    [MySqlFact]
    public async Task Setup_and_changes_are_refused_in_the_wrong_state()
    {
        var user = await CreateUser();
        var browser = await SignIn(user);
        foreach (var url in new[] { "replace", "recovery-codes", "disable", "setup" })
            await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/{url}", new { password = Password, code = "123456" }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/confirm", new { code = "123456" }));

        var account = await CreateAccountWithMfa();
        await AssertStatus(HttpStatusCode.BadRequest, account.Browser.Post($"{Mfa}/setup/email-code"));
        await AssertStatus(HttpStatusCode.BadRequest, account.Browser.Post($"{Mfa}/setup", new { password = Password, code = "ABCD2345" }));
    }
    #endregion

    #region Changes, Roles and Password Reset
    [MySqlTheory]
    [InlineData("replace")]
    [InlineData("recovery-codes")]
    [InlineData("disable")]
    public async Task Changes_need_both_the_password_and_a_code(string url)
    {
        var account = await CreateAccountWithMfa();
        var code = account.RecoveryCodes[0];

        await AssertStatus(HttpStatusCode.BadRequest, account.Browser.Post($"{Mfa}/{url}", new { password = "wrong-password", code }));
        await AssertStatus(HttpStatusCode.BadRequest, account.Browser.Post($"{Mfa}/{url}", new { password = Password, code = WrongCode(account.Secret) }));
        await AssertStatus(HttpStatusCode.BadRequest, account.Browser.Post($"{Mfa}/{url}", new { password = Password }));
        await AssertStatus(HttpStatusCode.OK, account.Browser.Post($"{Mfa}/{url}", new { password = Password, code })); // Not used up by the wrong password.
    }

    [MySqlFact]
    public async Task An_admin_cannot_turn_mfa_off_but_can_replace_the_app()
    {
        var admin = await CreateAccountWithMfa(Roles.Admin);

        await AssertStatus(HttpStatusCode.Forbidden,
            admin.Browser.Post($"{Mfa}/disable", new { password = Password, code = admin.RecoveryCodes[0] }));

        Assert.NotNull(await GetEnabledAt(admin.User));
        Assert.Contains("\"isRequired\":true", await AssertStatus(HttpStatusCode.OK, admin.Browser.Get(Mfa)));
        var secret = await ReadSecret(await admin.Browser.Post($"{Mfa}/replace", new { password = Password, code = admin.RecoveryCodes[0] }));
        await AssertStatus(HttpStatusCode.OK, admin.Browser.Post($"{Mfa}/confirm", new { code = AppCode(secret) }));
    }

    [MySqlFact]
    public async Task The_role_from_the_database_decides_not_the_one_in_the_session()
    {
        var account = await CreateAccountWithMfa();
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == account.User.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, Roles.Admin)));

        await AssertStatus(HttpStatusCode.Forbidden,
            account.Browser.Post($"{Mfa}/disable", new { password = Password, code = account.RecoveryCodes[0] }));
    }

    [MySqlFact]
    public async Task A_password_reset_keeps_mfa_and_does_not_reveal_it()
    {
        var account = await CreateAccountWithMfa();
        var plain = await CreateUser();
        var pending = new Browser(api);
        await Login(pending, account.User);

        var bodies = new List<string>();
        foreach (var user in new[] { account.User, plain })
        {
            var visitor = new Browser(api);
            var requested = await AssertStatus(HttpStatusCode.OK, visitor.Post("/api/Auth/forgot-password", new { email = user.Email }));
            var email = await api.Email.WaitForAsync(user.Email, "Reset your password");
            var code = Regex.Match(email, ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;
            var reset = await AssertStatus(HttpStatusCode.OK, visitor.Post("/api/Auth/reset-password", new { email = user.Email, code, newPassword = "new-password" }));
            Assert.Empty(visitor.Cookies);
            bodies.Add(requested + reset + email.Replace(code, ""));
        }
        Assert.Equal(bodies[0], bodies[1]);

        await AssertStatus(HttpStatusCode.Unauthorized, SecondStep(pending, account.RecoveryCodes[0])); // The old password check.
        Assert.NotNull(await GetEnabledAt(account.User));
        var browser = new Browser(api);
        Assert.Contains("\"mfaRequired\":true", await AssertStatus(HttpStatusCode.OK, Login(browser, account.User, "new-password")));
        await AssertStatus(HttpStatusCode.Unauthorized, browser.Get("/api/Account"));
        await AssertStatus(HttpStatusCode.OK, SecondStep(browser, AppCode(account.Secret)));
    }

    [MySqlFact]
    public async Task Only_admins_see_which_admins_have_no_mfa()
    {
        const string url = "/api/Admin/accounts-without-mfa";
        var protectedAdmin = await CreateAccountWithMfa(Roles.Admin);
        var openAdmin = await CreateUser(Roles.Admin);
        var user = await CreateUser();

        await AssertStatus(HttpStatusCode.Unauthorized, new Browser(api).Get(url));
        await AssertStatus(HttpStatusCode.Forbidden, (await SignIn(user)).Get(url));

        var body = await AssertStatus(HttpStatusCode.OK, protectedAdmin.Browser.Get($"{url}?pageSize=100"));
        Assert.Contains($"\"{openAdmin.Username}\"", body);
        Assert.DoesNotContain(protectedAdmin.User.Username, body);
        Assert.DoesNotContain(user.Username, body);
        var item = JsonDocument.Parse(body).RootElement.GetProperty("items")[0];
        Assert.Equal(["email", "id", "name", "role", "surname", "username"], item.EnumerateObject().Select(p => p.Name).Order());

        var total = JsonDocument.Parse(body).RootElement.GetProperty("totalCount").GetInt32();
        var firstPage = JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, protectedAdmin.Browser.Get($"{url}?pageSize=1"))).RootElement;
        Assert.Equal((total, 1), (firstPage.GetProperty("totalCount").GetInt32(), firstPage.GetProperty("items").GetArrayLength()));
    }
    #endregion

    #region Overlapping Session Changes
    [MySqlFact]
    public async Task A_password_reset_also_revokes_a_session_created_at_the_same_moment()
    {
        var user = await CreateUser();
        using var scope = api.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var loaded = (await users.FindByIdAsync(user.Id))!; // The reset has read version 0.
        await IncreaseSessionVersion(user); // An MFA confirmation finishes and issues a token with version 1.

        loaded.PasswordHash = "new-hash";
        loaded.SessionVersion++;
        await users.SaveAndRevokeSessionsAsync(loaded);

        var stored = await Query(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id));
        Assert.Equal((2, "new-hash"), (stored.SessionVersion, stored.PasswordHash));
    }

    [MySqlFact]
    public async Task An_mfa_change_is_refused_when_a_password_reset_finishes_first()
    {
        var account = await CreateAccountWithMfa();
        using var scope = api.Services.CreateScope();
        var loaded = (await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByIdAsync(account.User.Id))!;
        await IncreaseSessionVersion(account.User);

        loaded.SessionVersion++;
        Assert.False(await scope.ServiceProvider.GetRequiredService<IUserMfaRepository>().TrySaveChangesAsync());
    }

    private Task IncreaseSessionVersion(User user) => api.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id)
        .ExecuteUpdateAsync(s => s.SetProperty(u => u.SessionVersion, u => u.SessionVersion + 1)));
    #endregion

    #region Storage
    [MySqlFact]
    public async Task The_database_and_audit_log_contain_no_readable_secrets()
    {
        var account = await CreateAccountWithMfa();
        var appCode = AppCode(account.Secret);
        await account.Browser.Post($"{Mfa}/disable", new { password = "wrong-password", code = appCode });
        await account.Browser.Post($"{Mfa}/replace", new { password = Password, code = account.RecoveryCodes[0] });

        await api.WithDbAsync(async db =>
        {
            var row = await db.UserMfas.SingleAsync(m => m.UserId == account.User.Id);
            var rawSecret = Convert.ToHexString(Base32Encoding.ToBytes(account.Secret));
            Assert.DoesNotContain(rawSecret, Convert.ToHexString(row.Secret!));
            Assert.NotNull(row.PendingSecret);

            var hashes = await db.MfaRecoveryCodes.Where(c => c.UserId == account.User.Id).Select(c => c.CodeHash).ToListAsync();
            Assert.Equal(9, hashes.Count);
            Assert.Contains(RecoveryCodes.Hash(account.RecoveryCodes[1], account.User.Id), hashes);

            var audit = string.Concat(await db.AuditLogs.Where(a => a.EntityId == account.User.Id.ToString()).Select(a => a.OldValues + a.NewValues).ToListAsync());
            Assert.Contains("MfaEnabledAt", audit);
            var secrets = account.RecoveryCodes.Concat(hashes).Concat([account.Secret, Convert.ToBase64String(row.Secret!), Convert.ToBase64String(row.PendingSecret!), $"\"{appCode}\"", "wrong-password"]);
            Assert.All(secrets, secret => Assert.DoesNotContain(secret, audit));
        });
    }

    [MySqlFact]
    public async Task A_secret_copied_from_another_user_does_not_work()
    {
        var account = await CreateAccountWithMfa();
        var attacker = await CreateAccountWithMfa();
        var copied = await Query(db => db.UserMfas.Where(m => m.UserId == attacker.User.Id).Select(m => m.Secret).SingleAsync());
        await api.WithDbAsync(db => db.UserMfas.Where(m => m.UserId == account.User.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Secret, copied)));
        var browser = new Browser(api);
        await Login(browser, account.User);

        await AssertStatus(HttpStatusCode.BadRequest, SecondStep(browser, AppCode(attacker.Secret)));
        await AssertStatus(HttpStatusCode.OK, SecondStep(browser, account.RecoveryCodes[0])); // Works without the encrypted secret.
    }
    #endregion
}
