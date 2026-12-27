using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Connecting and disconnecting Google on an account, and Google as confirmation of identity.</summary>
[Collection(ApiCollection.Name)]
public class GoogleAccountApiTests(ApiFactory api) : GoogleTestBase(api)
{
    #region Helpers
    private Task<string> ConnectCode(Browser browser, User user) => RequestCode(browser, user, $"{Account}/connect/email-code", "to connect your Google account");
    private Task<string> DisconnectCode(Browser browser, User user) => RequestCode(browser, user, $"{Account}/disconnect/email-code", "to disconnect your Google account");

    private async Task<(User User, Browser Browser, GoogleProfile Profile)> CreateConnected()
    {
        var user = await CreateWithPassword();
        var profile = GoogleProfile.New() with { Email = user.Email };
        var browser = await Google(profile);
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/link", new { password = Password }));
        return (await Reload(user), browser, profile);
    }

    private async Task<(User User, Browser Browser, GoogleProfile Profile, string Secret, List<string> Codes)> CreatePasswordlessWithMfa()
    {
        var (user, browser, profile) = await CreatePasswordless();
        var emailCode = await RequestCode(browser, user, $"{Mfa}/setup/email-code", "start setting up two-factor");
        await Confirm(browser, profile, "MfaSetup");
        var (secret, codes) = await FinishSetup(user, browser, new { code = emailCode });
        return (user, browser, profile, secret, codes);
    }
    #endregion

    #region Connecting
    [MySqlFact]
    public async Task Connecting_needs_the_password_and_an_emailed_code()
    {
        var user = await CreateWithPassword();
        var browser = await SignIn(user);
        var otherSession = await SignIn(user);
        var profile = GoogleProfile.New(); // The email may be different.
        await StartConnecting(browser, profile);
        await AssertStep("Connect", browser);
        Assert.Null((await Reload(user)).GoogleSubject);
        var code = await ConnectCode(browser, user);

        foreach (var wrong in new object[] { new { password = "wrong", code }, new { password = Password, code = "AAAA2222" }, new { code }, new { password = "", code } })
            await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/connect", wrong));
        Assert.Null((await Reload(user)).GoogleSubject);

        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Account}/connect", new { password = Password, code }));

        var saved = await Reload(user);
        Assert.Equal((profile.Subject, user.Email), (saved.GoogleSubject, saved.Email));
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        await AssertStatus(HttpStatusCode.Unauthorized, otherSession.Get("/api/Account"));
        await Api.Email.WaitForAsync(user.Email, "Google is connected to your account");
        Assert.Single(await GetAudit(user, AuditAction.GoogleConnected));
        await AssertStep("SignedIn", await Google(profile));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/connect/start"));
    }

    [MySqlFact]
    public async Task With_mfa_connecting_and_disconnecting_need_a_code_from_the_app_or_a_recovery_code()
    {
        var user = await CreateWithPassword();
        var browser = await SignIn(user);
        var (secret, codes) = await TurnMfaOn(user, browser);
        var profile = GoogleProfile.New();
        await StartConnecting(browser, profile);

        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/connect/email-code"));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/connect", new { password = "wrong", code = codes[0] }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/connect", new { password = Password, code = "000000" }));
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Account}/connect", new { password = Password, code = AppCode(secret) }));
        Assert.Equal(profile.Subject, (await Reload(user)).GoogleSubject);

        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/disconnect", new { password = "wrong", code = codes[0] }));
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Account}/disconnect", new { password = Password, code = codes[0] }));
        Assert.Null((await Reload(user)).GoogleSubject);
    }

    [MySqlFact]
    public async Task A_cookie_of_one_user_or_purpose_does_not_work_for_another()
    {
        var (user, other) = (await CreateWithPassword(), await CreateWithPassword());
        var (browser, otherBrowser) = (await SignIn(user), await SignIn(other));
        await StartConnecting(browser, GoogleProfile.New());
        var code = await ConnectCode(otherBrowser, other);

        otherBrowser.Cookies["googleStep"] = browser.Cookies["googleStep"];
        await AssertStatus(HttpStatusCode.BadRequest, otherBrowser.Post($"{Account}/connect", new { password = Password, code }));

        // A sign-in does not connect an account, not even with the right session.
        otherBrowser.Cookies["googleStep"] = (await Google(GoogleProfile.New())).Cookies["googleStep"];
        await AssertStatus(HttpStatusCode.BadRequest, otherBrowser.Post($"{Account}/connect", new { password = Password, code }));
        // And a step for connecting does not create an account.
        await AssertStatus(HttpStatusCode.BadRequest, browser.Copy().Post($"{Auth}/register", Registration(NewName())));

        // A password reset cancels what was started before it.
        var ownCode = await ConnectCode(browser, user);
        await Api.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.SessionVersion, u => u.SessionVersion + 1)));
        var newSession = await SignIn(user);
        newSession.Cookies["googleStep"] = browser.Cookies["googleStep"];
        await AssertStatus(HttpStatusCode.BadRequest, newSession.Post($"{Account}/connect", new { password = Password, code = ownCode }));

        Assert.Null((await Reload(user)).GoogleSubject);
        Assert.Null((await Reload(other)).GoogleSubject);
    }

    [MySqlFact]
    public async Task A_google_account_of_another_user_is_refused()
    {
        var (_, _, profile) = await CreatePasswordless();
        var user = await CreateWithPassword();
        var browser = await StartConnecting(await SignIn(user), profile);
        var result = await Result(browser);
        Assert.Equal("Error", result.GetProperty("step").GetString());
        Assert.Contains("another Voyra account", result.GetProperty("message").GetString());
    }

    [MySqlFact]
    public async Task One_google_account_cannot_be_connected_to_two_users_at_the_same_moment()
    {
        var profile = GoogleProfile.New();
        var users = new[] { await CreateWithPassword(), await CreateWithPassword() };
        var requests = new List<(Browser Browser, string Code)>();
        foreach (var user in users)
        {
            var browser = await StartConnecting(await SignIn(user), profile);
            requests.Add((browser, await ConnectCode(browser, user)));
        }

        var responses = await Task.WhenAll(requests.Select(r => r.Browser.Post($"{Account}/connect", new { password = Password, code = r.Code })));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], responses.Select(r => r.StatusCode).Order());
        Assert.Contains("another Voyra account", await responses.Single(r => r.StatusCode != HttpStatusCode.OK).Content.ReadAsStringAsync());
        Assert.Equal(1, await Query(db => db.Users.CountAsync(u => u.GoogleSubject == profile.Subject)));
    }

    [MySqlFact]
    public async Task Emailed_codes_work_only_for_their_own_purpose()
    {
        var (user, browser, _) = await CreateConnected();
        var other = await CreateWithPassword();
        var otherBrowser = await StartConnecting(await SignIn(other), GoogleProfile.New());
        var connectCode = await ConnectCode(otherBrowser, other);
        var disconnectCode = await DisconnectCode(browser, user);

        await AssertStatus(HttpStatusCode.BadRequest, otherBrowser.Post($"{Mfa}/setup", new { password = Password, code = connectCode }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code = disconnectCode }));
        await AssertStatus(HttpStatusCode.BadRequest, otherBrowser.Post($"{Account}/connect", new { password = Password, code = disconnectCode }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post("/api/Auth/reset-password", new { email = user.Email, code = disconnectCode, newPassword = "new-password" }));
    }
    #endregion

    #region Disconnecting
    [MySqlFact]
    public async Task Disconnecting_needs_confirmation_and_signs_out_the_other_sessions()
    {
        var (user, browser, profile) = await CreateConnected();
        var otherSession = await Google(profile);
        var code = await DisconnectCode(browser, user);

        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/disconnect", new { password = "wrong", code }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/disconnect", new { code }));
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Account}/disconnect", new { password = Password, code }));

        var saved = await Reload(user);
        Assert.Equal((null, null), (saved.GoogleSubject, saved.GoogleConnectedAt));
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        await AssertStatus(HttpStatusCode.Unauthorized, otherSession.Get("/api/Account"));
        await Api.Email.WaitForAsync(user.Email, "Google is disconnected from your account");
        Assert.Single(await GetAudit(user, AuditAction.GoogleDisconnected));
        await AssertStep("EnterPassword", await Google(profile));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/disconnect", new { password = Password, code }));
    }

    [MySqlFact]
    public async Task Google_cannot_be_disconnected_when_it_is_the_only_way_to_sign_in()
    {
        var (user, browser, profile, secret, codes) = await CreatePasswordlessWithMfa();

        Assert.Contains("Add a password first", await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/disconnect/email-code")));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/confirm", new { action = "GoogleDisconnect" }));
        foreach (var confirmation in new object[] { new { code = AppCode(secret) }, new { password = "anything", code = codes[0] }, new { } })
            await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/disconnect", confirmation));
        Assert.Equal(profile.Subject, (await Reload(user)).GoogleSubject);

        // The database refuses it too, whatever the application does.
        await Assert.ThrowsAnyAsync<Exception>(() => Api.WithDbAsync(db =>
            db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.GoogleSubject, (string?)null))));
    }

    [MySqlFact]
    public async Task Simultaneous_disconnections_happen_once()
    {
        var user = await CreateWithPassword();
        var browser = await SignIn(user);
        var (_, codes) = await TurnMfaOn(user, browser);
        await StartConnecting(browser, GoogleProfile.New());
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Account}/connect", new { password = Password, code = codes[0] }));

        var responses = await Task.WhenAll(codes.Skip(1).Take(3).Select(code => browser.Copy().Post($"{Account}/disconnect", new { password = Password, code })));

        // A slower request can also find that its session has already been signed out.
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.True(r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized));
        Assert.Single(await GetAudit(user, AuditAction.GoogleDisconnected));
    }
    #endregion

    #region MFA Without a Password
    [MySqlFact]
    public async Task Setup_needs_a_google_confirmation_and_an_emailed_code()
    {
        var (user, browser, profile) = await CreatePasswordless();
        var code = await RequestCode(browser, user, $"{Mfa}/setup/email-code", "start setting up two-factor");

        foreach (var attempt in new object[] { new { code }, new { password = "", code }, new { password = "password1", code } })
            await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", attempt));
        await Confirm(browser, profile, "MfaSetup");
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { code = "AAAA2222" }));

        // The wrong code did not use up the confirmation.
        await FinishSetup(user, browser, new { code });
        Assert.NotNull((await Reload(user)).MfaEnabledAt);
    }

    [MySqlTheory]
    [InlineData("replace", "MfaReplaceApp")]
    [InlineData("recovery-codes", "MfaNewRecoveryCodes")]
    [InlineData("disable", "MfaDisable")]
    public async Task Changes_need_a_google_confirmation_for_that_action_and_a_code(string endpoint, string action)
    {
        var (user, browser, profile, secret, codes) = await CreatePasswordlessWithMfa();
        var url = $"{Mfa}/{endpoint}";

        await AssertStatus(HttpStatusCode.BadRequest, browser.Post(url, new { code = codes[0] }));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post(url, new { password = "password1", code = codes[0] }));
        Assert.All(await GetAudit(user, AuditAction.MfaFailed), a => Assert.Contains("NoGoogleConfirmation", a.NewValues));

        await Confirm(browser, profile, action == "MfaDisable" ? "MfaReplaceApp" : "MfaDisable");
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post(url, new { code = codes[0] }));

        await Confirm(browser, profile, action);
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post(url, new { code = "000000" }));
        var repeated = browser.Copy();
        await AssertStatus(HttpStatusCode.OK, browser.Post(url, new { code = codes[0] })); // Still unused after the refusals.

        if (endpoint == "disable")
        {
            Assert.Null((await Reload(user)).MfaEnabledAt);
            return;
        }
        // The confirmation works once.
        await Api.WithDbAsync(db => db.UserMfas.Where(m => m.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.FailedAttempts, 0)));
        await AssertStatus(HttpStatusCode.BadRequest, repeated.Post(url, new { code = AppCode(secret) }));
        Assert.Contains("UsedGoogleConfirmation", (await GetAudit(user, AuditAction.MfaFailed))[^1].NewValues);
    }

    [MySqlFact]
    public async Task A_confirmation_works_only_for_its_user_and_session_version()
    {
        var first = await CreatePasswordlessWithMfa();
        var second = await CreatePasswordlessWithMfa();
        await Confirm(first.Browser, first.Profile, "MfaDisable");

        second.Browser.Cookies["googleProof"] = first.Browser.Cookies["googleProof"];
        await AssertStatus(HttpStatusCode.BadRequest, second.Browser.Post($"{Mfa}/disable", new { code = second.Codes[0] }));

        await Api.WithDbAsync(db => db.Users.Where(u => u.Id == first.User.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.SessionVersion, u => u.SessionVersion + 1)));
        var newSession = await Google(first.Profile);
        await AssertStatus(HttpStatusCode.OK, newSession.Post("/api/Auth/login/mfa", new { code = first.Codes[1] }));
        newSession.Cookies["googleProof"] = first.Browser.Cookies["googleProof"];
        await AssertStatus(HttpStatusCode.BadRequest, newSession.Post($"{Mfa}/disable", new { code = first.Codes[0] }));

        Assert.NotNull((await Reload(first.User)).MfaEnabledAt);
        Assert.NotNull((await Reload(second.User)).MfaEnabledAt);
    }

    [MySqlFact]
    public async Task A_confirmation_with_another_google_account_is_refused()
    {
        var (_, browser, _) = await CreatePasswordless();
        await Return(browser, Api.Google.Approve(await Start(browser, $"{Account}/confirm", new { action = "MfaSetup" }), GoogleProfile.New()));

        Assert.Contains("not the Google account", (await Result(browser)).GetProperty("message").GetString());
        Assert.DoesNotContain("googleProof", browser.Cookies.Keys);
    }

    [MySqlFact]
    public async Task An_account_with_a_password_always_needs_it_even_with_google_connected()
    {
        var (user, browser, profile) = await CreateConnected();
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Account}/confirm", new { action = "MfaSetup" }));
        var (_, codes) = await TurnMfaOn(user, browser);

        // A valid proof that exists because the password was added later. It must not replace the password.
        var passwordless = await CreatePasswordlessWithMfa();
        await Confirm(passwordless.Browser, passwordless.Profile, "MfaDisable");
        await Api.WithDbAsync(db => db.Users.Where(u => u.Id == passwordless.User.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, user.PasswordHash)));
        await AssertStatus(HttpStatusCode.BadRequest, passwordless.Browser.Post($"{Mfa}/disable", new { code = passwordless.Codes[0] }));
        await AssertStatus(HttpStatusCode.OK, passwordless.Browser.Post($"{Mfa}/disable", new { password = Password, code = passwordless.Codes[0] }));

        foreach (var endpoint in new[] { "replace", "recovery-codes", "disable" })
            await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/{endpoint}", new { code = codes[0] }));
        await AssertStep("MfaRequired", await Google(profile));
        Assert.NotNull((await Reload(user)).MfaEnabledAt);
    }
    #endregion
}
