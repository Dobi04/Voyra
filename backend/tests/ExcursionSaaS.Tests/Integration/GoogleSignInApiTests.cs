using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Net;
using System.Text.Json;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Signing in and registering with Google, up to the session.</summary>
[Collection(ApiCollection.Name)]
public class GoogleSignInApiTests(ApiFactory api) : GoogleTestBase(api)
{
    #region Request to Google
    [MySqlFact]
    public async Task Start_asks_google_for_a_code_with_state_nonce_and_pkce()
    {
        var browser = new Browser(Api);

        var url = new Uri(await Start(browser));

        Assert.Equal("https://accounts.google.com/o/oauth2/v2/auth", url.GetLeftPart(UriPartial.Path));
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        Assert.Equal(("code", "openid email profile", "S256", "select_account", FakeGoogle.RedirectUri),
            (query["response_type"], query["scope"], query["code_challenge_method"], query["prompt"], query["redirect_uri"]));
        Assert.Equal(43, query["code_challenge"]!.Length);
        Assert.Equal(64, query["state"]!.Length);
        Assert.Equal(64, query["nonce"]!.Length);
        Assert.NotEqual(query["state"], query["nonce"]);

        var cookie = Assert.Single(browser.LastSetCookies).ToLowerInvariant();
        foreach (var attribute in new[] { "googleflow=", "httponly", "secure", "samesite=lax", "path=/api/auth/google" })
            Assert.Contains(attribute, cookie);
        foreach (var secret in new[] { query["state"]!, query["nonce"]! })
            Assert.DoesNotContain(secret, browser.Cookies["googleFlow"]);
    }

    [MySqlFact]
    public async Task The_host_header_does_not_change_the_return_address()
    {
        using var client = Api.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Auth}/start") { Content = System.Net.Http.Json.JsonContent.Create(new { }) };
        request.Headers.Host = "evil.example";
        request.Headers.Add("X-Forwarded-Host", "evil.example");

        var body = await AssertStatus(HttpStatusCode.OK, client.SendAsync(request));

        Assert.Contains(Uri.EscapeDataString(FakeGoogle.RedirectUri), body);
        Assert.DoesNotContain("evil", body);
    }

    [MySqlTheory]
    [InlineData("/organisations/5?tab=1", "/organisations/5?tab=1")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/\t/evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("/api/Auth/logout", "/")]
    [InlineData("/auth/google", "/")]
    [InlineData(null, "/")]
    public async Task Only_paths_inside_the_application_are_opened_after_signing_in(string? requested, string expected)
    {
        var browser = new Browser(Api);
        await Return(browser, Api.Google.Approve(await Start(browser, body: new { returnPath = requested }), GoogleProfile.New()));
        Assert.Equal(expected, (await Result(browser)).GetProperty("returnPath").GetString());
    }

    [MySqlFact]
    public Task A_long_page_address_does_not_stop_the_sign_in() =>
        Only_paths_inside_the_application_are_opened_after_signing_in("/organisations?q=" + new string('a', 2000), "/");
    #endregion

    #region New Accounts
    [MySqlFact]
    public async Task A_new_user_chooses_a_username_and_gets_an_account()
    {
        var profile = GoogleProfile.New();
        var browser = await Google(profile);

        var result = await Result(browser);
        Assert.Equal(("ChooseUsername", profile.Email, "Ana", "Anić"), (result.GetProperty("step").GetString(),
            result.GetProperty("email").GetString(), result.GetProperty("name").GetString(), result.GetProperty("surname").GetString()));
        Assert.StartsWith("ana.anic", result.GetProperty("suggestedUsername").GetString());
        Assert.DoesNotContain(profile.Subject, result.ToString());
        // Nothing exists until the username is chosen.
        Assert.Equal(["googleStep"], browser.Cookies.Keys);
        Assert.Equal(0, await Query(db => db.Users.CountAsync(u => u.Email == profile.Email)));

        var name = NewName();
        var body = await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/register",
            new { name = "Ana", surname = "Anic", username = name, role = "Admin", email = "other@example.test" }));

        Assert.Contains("\"token\":\"\"", body);
        Assert.Equal(["authToken"], browser.Cookies.Keys);
        var user = await Query(db => db.Users.SingleAsync(u => u.Username == name));
        Assert.Equal((Roles.User, true, (string?)null, profile.Subject, profile.Email),
            (user.Role, user.isEmailVerified, user.PasswordHash, user.GoogleSubject, user.Email));
        var account = await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        Assert.Contains("\"hasPassword\":false", account);
        Assert.DoesNotContain(profile.Subject, account);
        Assert.Contains("Google", Assert.Single(await GetAudit(user, AuditAction.Login)).NewValues);
    }

    [MySqlFact]
    public async Task A_registration_cannot_be_repeated_with_the_same_cookie()
    {
        var browser = await Google(GoogleProfile.New());
        var copy = browser.Copy();
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/register", Registration(NewName())));
        await AssertStatus(HttpStatusCode.BadRequest, copy.Post($"{Auth}/register", Registration(NewName())));
    }

    [MySqlFact]
    public async Task Registration_needs_a_return_from_google_and_valid_input()
    {
        await AssertStatus(HttpStatusCode.BadRequest, new Browser(Api).Post($"{Auth}/register", Registration(NewName())));

        var browser = await Google(GoogleProfile.New());
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Auth}/register", Registration("ab")));
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Auth}/register", Registration(new string('a', 51))));
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/register", Registration("abc" + NewName()[..5])));
    }

    [MySqlFact]
    public async Task A_username_in_use_or_reserved_is_refused_and_another_can_be_chosen()
    {
        var existing = await CreateWithPassword();
        var reserved = NewName();
        await AssertStatus(HttpStatusCode.OK, new Browser(Api).Post("/api/Auth/register",
            new { name = "A", surname = "B", username = reserved, email = $"{reserved}@example.test", password = "password1" }));
        var browser = await Google(GoogleProfile.New());

        Assert.Contains("This username is already in use.", await AssertStatus(HttpStatusCode.BadRequest,
            browser.Post($"{Auth}/register", Registration(existing.Username.ToUpperInvariant()))));
        Assert.Contains("This username is already in use.", await AssertStatus(HttpStatusCode.BadRequest,
            browser.Post($"{Auth}/register", Registration(reserved))));

        // The reservation ends with the code.
        await Api.WithDbAsync(db => db.PendingUserRegistrations.Where(r => r.Username == reserved)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.VerificationCodeExpiry, DateTime.UtcNow.AddMinutes(-1))));
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/register", Registration(reserved)));
    }

    /// <summary>Otherwise registering a new username with someone's email, then trying it here, would show whether that email has an account.</summary>
    [MySqlFact]
    public async Task A_reserved_username_does_not_reveal_whether_an_email_has_an_account()
    {
        var existing = await CreateWithPassword();
        var browser = await Google(GoogleProfile.New());

        foreach (var email in new[] { existing.Email, $"{NewName()}@example.test" })
        {
            var username = NewName();
            await AssertStatus(HttpStatusCode.OK, new Browser(Api).Post("/api/Auth/register",
                new { name = "A", surname = "B", username, email, password = "password1" }));
            Assert.Contains("already in use", await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Auth}/register", Registration(username))));
        }
    }

    [MySqlFact]
    public async Task An_unfinished_registration_with_the_same_email_is_replaced()
    {
        var profile = GoogleProfile.New();
        var name = NewName();
        await AssertStatus(HttpStatusCode.OK, new Browser(Api).Post("/api/Auth/register",
            new { name = "A", surname = "B", username = name, email = profile.Email, password = "password1" }));

        var browser = await Google(profile);
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/register", Registration(name)));

        Assert.Equal(0, await Query(db => db.PendingUserRegistrations.CountAsync(r => r.Email == profile.Email)));
        // Whoever started it does not get in with their password.
        await AssertStatus(HttpStatusCode.Unauthorized, new Browser(Api).Post("/api/Auth/login", new { username = name, password = "password1" }));
    }

    [MySqlFact]
    public async Task Simultaneous_registrations_create_one_account()
    {
        var profile = GoogleProfile.New();
        var (first, second) = (await Google(profile), await Google(profile));
        var sameName = NewName();
        var (third, fourth) = (await Google(GoogleProfile.New()), await Google(GoogleProfile.New()));

        var sameGoogle = await Task.WhenAll(first.Post($"{Auth}/register", Registration(NewName())), second.Post($"{Auth}/register", Registration(NewName())));
        var sameUsername = await Task.WhenAll(third.Post($"{Auth}/register", Registration(sameName)), fourth.Post($"{Auth}/register", Registration(sameName)));

        foreach (var pair in new[] { sameGoogle, sameUsername })
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.BadRequest], pair.Select(r => r.StatusCode).Order());
        Assert.Equal(1, await Query(db => db.Users.CountAsync(u => u.GoogleSubject == profile.Subject)));
        Assert.Contains("already in use", await sameUsername.Single(r => r.StatusCode != HttpStatusCode.OK).Content.ReadAsStringAsync());
    }
    #endregion

    #region Connected Accounts
    [MySqlFact]
    public async Task A_connected_account_is_found_by_its_identifier_even_after_the_email_changed()
    {
        var (user, _, profile) = await CreatePasswordless();
        var owner = await CreateWithPassword(); // Someone else now has the new address in Voyra.

        var browser = await Google(profile with { Email = owner.Email });

        await AssertStep("SignedIn", browser);
        Assert.Contains($"\"username\":\"{user.Username}\"", await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Auth/me")));
        Assert.Equal(user.Email, (await Reload(user)).Email);
    }

    [MySqlFact]
    public async Task The_session_cookie_stays_strict_and_works_after_the_return()
    {
        var (_, _, profile) = await CreatePasswordless();
        var browser = new Browser(Api);
        var callback = Api.Google.Approve(await Start(browser), profile);

        await browser.Get(callback);

        var cookie = Assert.Single(browser.LastSetCookies, c => c.StartsWith("authToken=")).ToLowerInvariant();
        foreach (var attribute in new[] { "httponly", "secure", "samesite=strict" })
            Assert.Contains(attribute, cookie);
        Assert.Contains("samesite=strict", Assert.Single(browser.LastSetCookies, c => c.StartsWith("googleStep=")).ToLowerInvariant());
        Assert.DoesNotContain("googleFlow", browser.Cookies.Keys);
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
    }

    [MySqlFact]
    public async Task Identifiers_that_differ_only_in_case_are_different_accounts()
    {
        var profile = GoogleProfile.New() with { Subject = $"abc{NewName()}" };
        var browser = await Google(profile);
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/register", Registration(NewName())));

        await AssertStep("ChooseUsername", await Google(GoogleProfile.New() with { Subject = profile.Subject.ToUpperInvariant() }));
    }
    #endregion

    #region Account with the Same Email
    [MySqlFact]
    public async Task An_account_with_the_same_email_is_connected_only_after_its_password()
    {
        var user = await CreateWithPassword();
        var otherSession = await SignIn(user);
        var profile = GoogleProfile.New() with { Email = user.Email };
        var browser = await Google(profile);

        await AssertStep("EnterPassword", browser);
        Assert.Equal(["googleStep"], browser.Cookies.Keys);
        Assert.Contains("The password is wrong.", await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Auth}/link", new { password = "wrong" })));
        Assert.Null((await Reload(user)).GoogleSubject);
        Assert.Contains("WrongPassword", Assert.Single(await GetAudit(user, AuditAction.LoginFailed)).NewValues);
        // The other steps do not accept this cookie.
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Auth}/register", Registration(NewName())));

        var copy = browser.Copy();
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/link", new { password = Password }));

        Assert.Equal(profile.Subject, (await Reload(user)).GoogleSubject);
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        await AssertStatus(HttpStatusCode.Unauthorized, otherSession.Get("/api/Account"));
        await AssertStatus(HttpStatusCode.BadRequest, copy.Post($"{Auth}/link", new { password = Password }));
        await Api.Email.WaitForAsync(user.Email, "Google is connected to your account");
        Assert.Single(await GetAudit(user, AuditAction.GoogleConnected));
        await AssertStep("SignedIn", await Google(profile)); // The password is not needed again.
        await AssertStatus(HttpStatusCode.OK, Login(new Browser(Api), user)); // And still works.
    }

    [MySqlFact]
    public async Task Five_wrong_passwords_block_connecting_even_after_a_new_google_sign_in()
    {
        var user = await CreateWithPassword();
        var profile = GoogleProfile.New() with { Email = user.Email };
        var browser = await Google(profile);

        var statuses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
            (await browser.Copy().Post($"{Auth}/link", new { password = "wrong" })).StatusCode));

        Assert.Equal(5, statuses.Count(s => s == HttpStatusCode.BadRequest));
        Assert.Equal(3, statuses.Count(s => s == HttpStatusCode.TooManyRequests));
        await AssertStatus(HttpStatusCode.TooManyRequests, (await Google(profile)).Post($"{Auth}/link", new { password = Password }));
        Assert.Null((await Reload(user)).GoogleSubject);

        await Api.WithDbAsync(db => db.UserPasswordAttempts.Where(a => a.UserId == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.LastAttemptAt, DateTime.UtcNow.AddMinutes(-16))));
        await AssertStatus(HttpStatusCode.OK, (await Google(profile)).Post($"{Auth}/link", new { password = Password }));
    }

    [MySqlFact]
    public async Task A_password_reset_cancels_connecting_and_forgets_the_wrong_passwords()
    {
        var user = await CreateWithPassword();
        var profile = GoogleProfile.New() with { Email = user.Email };
        var browser = await Google(profile);
        for (var i = 0; i < 5; i++)
            await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Auth}/link", new { password = "wrong" }));

        var code = await RequestCode(new Browser(Api), user, "/api/Auth/forgot-password", new { email = user.Email }, "password");
        await AssertStatus(HttpStatusCode.OK, new Browser(Api).Post("/api/Auth/reset-password", new { email = user.Email, code, newPassword = "new-password" }));

        Assert.Contains("expired", await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Auth}/link", new { password = "new-password" })));
        Assert.Null((await Reload(user)).GoogleSubject);
        await AssertStatus(HttpStatusCode.OK, (await Google(profile)).Post($"{Auth}/link", new { password = "new-password" }));
    }

    [MySqlFact]
    public async Task With_mfa_the_account_is_connected_only_after_the_second_step()
    {
        var user = await CreateWithPassword();
        var (_, codes) = await TurnMfaOn(user, await SignIn(user));
        var logins = (await GetAudit(user, AuditAction.Login)).Count;
        var profile = GoogleProfile.New() with { Email = user.Email };
        var browser = await Google(profile);

        var body = await AssertStatus(HttpStatusCode.OK, browser.Post($"{Auth}/link", new { password = Password }));

        Assert.Contains("\"mfaRequired\":true", body);
        Assert.Equal(["mfaToken"], browser.Cookies.Keys);
        Assert.Null((await Reload(user)).GoogleSubject);
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post("/api/Auth/login/mfa", new { code = "000000" }));
        Assert.Null((await Reload(user)).GoogleSubject);
        Assert.Equal(logins, (await GetAudit(user, AuditAction.Login)).Count);

        await AssertStatus(HttpStatusCode.OK, browser.Post("/api/Auth/login/mfa", new { code = codes[0] }));
        Assert.Equal(profile.Subject, (await Reload(user)).GoogleSubject);
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        Assert.Contains("Google", (await GetAudit(user, AuditAction.Login))[^1].NewValues);
    }

    [MySqlFact]
    public async Task An_account_connected_to_another_google_account_is_refused()
    {
        var (user, _, _) = await CreatePasswordless();

        var browser = await Google(GoogleProfile.New() with { Email = user.Email });

        await AssertError("connected to another Google account", browser);
        Assert.Contains("OtherGoogleAccount", Assert.Single(await GetAudit(user, AuditAction.LoginFailed)).NewValues);
    }

    [MySqlFact]
    public async Task An_account_without_a_verified_email_is_refused()
    {
        var user = await CreateWithPassword(u => u.isEmailVerified = false);
        await AssertError("has not been verified", await Google(GoogleProfile.New() with { Email = user.Email }));
    }
    #endregion

    #region Two-Factor Authentication
    [MySqlFact]
    public async Task Google_does_not_replace_the_second_step()
    {
        var user = await CreateWithPassword();
        var profile = GoogleProfile.New() with { Email = user.Email };
        var session = await Google(profile);
        await AssertStatus(HttpStatusCode.OK, session.Post($"{Auth}/link", new { password = Password }));
        var (secret, _) = await TurnMfaOn(user, session);
        var logins = (await GetAudit(user, AuditAction.Login)).Count;

        var browser = await Google(profile);

        await AssertStep("MfaRequired", browser);
        Assert.DoesNotContain("authToken", browser.Cookies.Keys);
        await AssertStatus(HttpStatusCode.Unauthorized, browser.Get("/api/Account"));
        Assert.Equal(logins, (await GetAudit(user, AuditAction.Login)).Count);
        await AssertStatus(HttpStatusCode.OK, browser.Post("/api/Auth/login/mfa", new { code = AppCode(secret) }));
        await AssertStatus(HttpStatusCode.OK, browser.Get("/api/Account"));
        var login = (await GetAudit(user, AuditAction.Login))[^1].NewValues!;
        Assert.Contains("Google", login);
        Assert.Contains("AuthenticatorApp", login);
    }
    #endregion

    #region Refused Returns
    public static TheoryData<string> BadTokens => new() { "nonce", "signature", "audience", "issuer", "expired", "azp", "subject", "unsigned" };

    [MySqlTheory]
    [MemberData(nameof(BadTokens))]
    public async Task A_wrong_id_token_is_refused(string problem)
    {
        var (_, _, profile) = await CreatePasswordless();

        var browser = await Google(profile, change: token =>
        {
            switch (problem)
            {
                case "nonce": token.Claims["nonce"] = "other"; break;
                case "signature":
                    var key = FakeGoogle.CreateKey();
                    key.KeyId = token.SigningCredentials.Key.KeyId;
                    token.SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256);
                    break;
                case "audience": token.Audience = "another-client"; break;
                case "issuer": token.Issuer = "https://evil.example"; break;
                case "expired": token.Expires = DateTime.UtcNow.AddMinutes(-2); break;
                case "azp": token.Claims["azp"] = "another-client"; break;
                case "subject": token.Claims.Remove("sub"); break;
                case "unsigned": token.SigningCredentials = null; break;
            }
        });

        await AssertError("could not confirm your Google account", browser);
    }

    [MySqlTheory]
    [InlineData(false)]
    [InlineData("false")]
    [InlineData(null)]
    public async Task An_unverified_email_is_refused(object? value)
    {
        var browser = await Google(GoogleProfile.New(), change: token =>
        {
            if (value == null) token.Claims.Remove("email_verified");
            else token.Claims["email_verified"] = value;
        });
        await AssertError("has not verified the email", browser);
    }

    [MySqlTheory]
    [InlineData("accounts.google.com", true)]
    [InlineData("https://accounts.google.com", "true")]
    public async Task Both_documented_forms_of_the_issuer_and_verified_email_are_accepted(string issuer, object verified)
    {
        var browser = await Google(GoogleProfile.New(), change: token => { token.Issuer = issuer; token.Claims["email_verified"] = verified; });
        await AssertStep("ChooseUsername", browser);
    }

    [MySqlFact]
    public async Task A_wrong_missing_or_repeated_state_is_refused()
    {
        var (_, _, profile) = await CreatePasswordless();
        var requests = Api.Google.TokenRequests;

        var wrong = new Browser(Api);
        var callback = Api.Google.Approve(await Start(wrong), profile);
        await Return(wrong, callback.Replace("state=", "state=x"));
        await AssertError("expired or was already used", wrong);

        var missing = new Browser(Api);
        callback = Api.Google.Approve(await Start(missing), profile);
        await Return(missing, callback[..callback.IndexOf('?')] + callback[callback.IndexOf("&code")..].Replace("&code", "?code"));
        await AssertError("expired or was already used", missing);

        // Another browser has no cookie, so a link with someone's code signs nobody in.
        var victim = new Browser(Api);
        await Return(victim, Api.Google.Approve(await Start(new Browser(Api)), profile));
        await AssertError("expired or was already used", victim);
        Assert.Equal(requests, Api.Google.TokenRequests);

        var browser = new Browser(Api);
        callback = Api.Google.Approve(await Start(browser), profile);
        var copy = browser.Copy(); // Keeps the cookie that the first return deletes.
        await Return(browser, callback);
        await AssertStep("SignedIn", browser);
        await Return(copy, callback);
        await AssertError("expired or was already used", copy);
        Assert.Equal(requests + 1, Api.Google.TokenRequests);
    }

    [MySqlTheory]
    [InlineData("access_denied", "You cancelled")]
    [InlineData("server_error<script>", "could not confirm")]
    public async Task An_error_from_google_returns_to_the_application_without_details(string error, string expected)
    {
        var browser = new Browser(Api);
        var state = System.Web.HttpUtility.ParseQueryString(new Uri(await Start(browser)).Query)["state"];
        await Return(browser, $"{Auth}/callback?state={state}&error={Uri.EscapeDataString(error)}");
        await AssertError(expected, browser);
    }

    [MySqlFact]
    public async Task A_code_from_another_sign_in_is_refused_by_pkce()
    {
        var (_, _, profile) = await CreatePasswordless();
        var attacker = new Browser(Api);
        var stolen = System.Web.HttpUtility.ParseQueryString(Api.Google.Approve(await Start(attacker), profile).Split('?')[1])["code"]!;

        var browser = new Browser(Api);
        var state = System.Web.HttpUtility.ParseQueryString(new Uri(await Start(browser)).Query)["state"];
        await Return(browser, $"{Auth}/callback?state={state}&code={Uri.EscapeDataString(stolen)}");

        await AssertError("could not confirm", browser);
    }

    [MySqlFact]
    public async Task Cookies_cannot_be_used_in_place_of_each_other()
    {
        var (_, _, profile) = await CreatePasswordless();
        var started = new Browser(Api);
        await Start(started);
        var chosen = await Google(GoogleProfile.New());

        var browser = new Browser(Api);
        browser.Cookies["googleStep"] = started.Cookies["googleFlow"];
        await AssertStep("Error", browser);
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Auth}/register", Registration(NewName())));

        browser.Cookies["googleStep"] = chosen.Cookies["googleStep"][..^2] + "AA"; // Changed.
        await AssertStep("Error", browser);

        browser.Cookies.Clear();
        browser.Cookies["authToken"] = chosen.Cookies["googleStep"];
        await AssertStatus(HttpStatusCode.Unauthorized, browser.Get("/api/Account"));
        browser.Cookies.Clear();
        browser.Cookies["mfaToken"] = chosen.Cookies["googleStep"];
        await AssertStatus(HttpStatusCode.Unauthorized, browser.Post("/api/Auth/login/mfa", new { code = "123456" }));

        // A step without a password step cannot be used for linking.
        await AssertStatus(HttpStatusCode.BadRequest, chosen.Post($"{Auth}/link", new { password = Password }));
        await AssertStatus(HttpStatusCode.BadRequest, (await Google(profile)).Post($"{Auth}/link", new { password = Password }));
    }
    #endregion

    #region Accounts Without a Password
    [MySqlTheory]
    [InlineData("password1")]
    [InlineData("dummy-password-for-timing")] // The public text of the hash that is used for timing.
    public async Task Password_login_is_refused_like_a_wrong_password(string password)
    {
        var (user, _, _) = await CreatePasswordless();
        var withPassword = await CreateWithPassword();

        var refused = await AssertStatus(HttpStatusCode.Unauthorized, Login(new Browser(Api), user, password));

        Assert.Equal(await AssertStatus(HttpStatusCode.Unauthorized, Login(new Browser(Api), withPassword, "wrong")), refused);
    }

    [MySqlFact]
    public async Task A_password_reset_adds_a_password_with_the_usual_answers()
    {
        var (user, browser, profile) = await CreatePasswordless();
        var withPassword = await CreateWithPassword();
        async Task<(string, string, string)> Reset(User account)
        {
            var visitor = new Browser(Api);
            var requested = await AssertStatus(HttpStatusCode.OK, visitor.Post("/api/Auth/forgot-password", new { email = account.Email }));
            var email = await Api.Email.WaitForAsync(account.Email, "</strong>");
            var code = System.Text.RegularExpressions.Regex.Match(email, ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;
            var changed = await AssertStatus(HttpStatusCode.OK, visitor.Post("/api/Auth/reset-password", new { email = account.Email, code, newPassword = "new-password" }));
            return (requested, changed, email.Replace(code, "").Replace(account.Name, ""));
        }

        Assert.Equal(await Reset(withPassword), await Reset(user));

        await AssertStatus(HttpStatusCode.Unauthorized, browser.Get("/api/Account"));
        await AssertStatus(HttpStatusCode.OK, Login(new Browser(Api), user, "new-password"));
        await AssertStep("SignedIn", await Google(profile));
    }
    #endregion

    #region Secrets
    [MySqlFact]
    public async Task The_audit_log_contains_no_identifiers_or_tokens_of_google()
    {
        var (user, _, profile) = await CreatePasswordless();
        await Google(profile);

        var entries = await Query(db => db.AuditLogs.Where(a => a.EntityName == nameof(User) && a.EntityId == user.Id.ToString()).ToListAsync());

        Assert.Contains(entries, a => a.Action == AuditAction.Create && JsonDocument.Parse(a.NewValues!).RootElement.GetProperty("GoogleSubject").GetString() == "***");
        Assert.DoesNotContain(profile.Subject, JsonSerializer.Serialize(entries));
    }
    #endregion
}
