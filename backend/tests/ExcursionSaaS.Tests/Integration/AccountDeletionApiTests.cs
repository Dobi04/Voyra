using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.Json;

namespace ExcursionSaaS.Tests.Integration;

public class AccountDeletionApiTests(ApiFactory api) : AccountDeletionTestBase(api), IClassFixture<ApiFactory>
{
    private const HttpStatusCode Ok = HttpStatusCode.OK, BadRequest = HttpStatusCode.BadRequest, Unauthorized = HttpStatusCode.Unauthorized, Conflict = HttpStatusCode.Conflict;

    #region Every kind of account
    public static TheoryData<string, bool, bool> Accounts
    {
        get
        {
            var data = new TheoryData<string, bool, bool>();
            foreach (var kind in new[] { "User", "Owner", "Manager", "Admin" })
                foreach (var hasPassword in new[] { true, false })
                    foreach (var hasMfa in new[] { true, false })
                        data.Add(kind, hasPassword, hasMfa);
            return data;
        }
    }

    [MySqlTheory]
    [MemberData(nameof(Accounts))]
    public async Task An_account_is_deleted_at_once_and_restored_only_after_login_and_confirmation(string kind, bool hasPassword, bool hasMfa)
    {
        await SignInNew(role: Roles.Admin); // So that an admin is not the last one.
        var (other, _) = await SignInNew();
        var account = await CreateAccount(kind == "Admin" ? Roles.Admin : Roles.User, hasPassword, hasMfa);
        var user = account.User;
        var id = kind switch
        {
            "Owner" => await CreateOrganisation(user, "Public", (other, Manager)),
            "Manager" => await CreateOrganisation(other, "Public", (user, Manager)),
            _ => await CreateOrganisation(other, "Public", (user, Participant))
        };
        var membership = await MembershipOf(id, user);
        var otherSession = account.Browser.Copy();
        var now = StopClock();

        var preview = await Preview(account.Browser);
        Assert.Equal(now.AddDays(30), preview.GetProperty("deletionDate").GetDateTime());
        Assert.Equal((hasPassword, hasMfa), (preview.GetProperty("hasPassword").GetBoolean(), preview.GetProperty("hasMfa").GetBoolean()));
        Assert.Equal(kind == "Owner" ? 1 : 0, preview.GetProperty("organisations").GetArrayLength());

        await Delete(account);

        Assert.DoesNotContain("authToken", account.Browser.Cookies.Keys);
        await AssertStatus(Unauthorized, otherSession.Get("/api/Account"));
        var deleted = await Reload(user);
        Assert.Equal((now, now.AddDays(30)), (deleted.DeactivatedAt, deleted.DeletionDueAt));
        Assert.Contains(now.AddDays(30).ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
            await Api.Email.WaitForSubjectAsync(user.Email, "Your account will be deleted"));
        Assert.Contains("\"CausedBy\": \"User\"", Assert.Single(await GetAudit(user, AuditAction.AccountDeletionRequested)).NewValues);

        var browser = await LogInToRestore(account);
        Assert.Contains("\"username\":null", await AssertStatus(Ok, browser.Get("/api/Auth/me")));
        Assert.NotNull((await Reload(user)).DeactivatedAt); // The login alone restores nothing.
        var info = await AssertStatus(Ok, browser.Get(RestoreUrl));
        Assert.Contains($"\"username\":\"{user.Username}\"", info);

        Assert.DoesNotContain("oken\":\"e", await AssertStatus(Ok, browser.Post(RestoreUrl)));

        Assert.Contains("authToken", browser.Cookies.Keys);
        Assert.DoesNotContain("restoreToken", browser.Cookies.Keys);
        // An owner or administrator without MFA is signed in, but must set it up first.
        var isBlocked = kind is "Owner" or "Admin" && !hasMfa;
        Assert.Contains($"\"mfaSetupRequired\":{(isBlocked ? "true" : "false")}", await AssertStatus(Ok, browser.Get("/api/Auth/me")));
        await AssertStatus(isBlocked ? HttpStatusCode.Forbidden : Ok, browser.Get("/api/Account"));
        await AssertStatus(Unauthorized, otherSession.Get("/api/Account")); // Old sessions stay ended.
        var restored = await Reload(user);
        Assert.Equal((null, null, user.Role), (restored.DeactivatedAt, restored.DeletionDueAt, restored.Role));
        Assert.Equal(hasMfa, restored.MfaEnabledAt != null);
        Assert.Equal(membership, await MembershipOf(id, user));
        await Api.Email.WaitForSubjectAsync(user.Email, "Your account is restored");
        Assert.Contains("\"CausedBy\": \"User\"", Assert.Single(await GetAudit(user, AuditAction.AccountRestored)).NewValues);
    }

    private Task<(OrganisationMemberRole, MemberSubscriptionStatus, DateTime)> MembershipOf(int id, User user) => Query(async db =>
    {
        var member = await db.OrganisationMembers.SingleAsync(m => m.OrganisationId == id && m.MemberId == user.Id);
        return (member.Role, member.PaymentStatus, member.JoinedAt);
    });
    #endregion

    #region Confirmation
    [MySqlFact]
    public async Task A_password_account_needs_the_password_and_the_code_for_deletion()
    {
        var account = await CreateAccount();
        var (user, browser) = (account.User, account.Browser);
        var otherCode = await RequestCode(browser, user, $"{Mfa}/setup/email-code", "start setting up two-factor");
        var code = await RequestCode(browser, user, $"{Deletion}/email-code", "delete your");
        var none = Array.Empty<object>();

        foreach (var body in new object[]
        {
            new { organisations = none }, new { password = Password, organisations = none }, new { code, organisations = none },
            new { password = "wrong-password", code, organisations = none }, new { password = Password, code = otherCode, organisations = none }
        })
            await AssertStatus(BadRequest, browser.Post(Deletion, body));
        Assert.Null((await Reload(user)).DeactivatedAt);
        // The code for deletion does not start MFA either.
        await AssertStatus(BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code }));

        // Wrong attempts have used the code up, so a new one is needed.
        await Delete(account);
    }

    [MySqlFact]
    public async Task An_account_with_mfa_gets_no_email_code_and_a_code_works_once()
    {
        var account = await CreateAccount(hasMfa: true);
        await AssertStatus(BadRequest, account.Browser.Post($"{Deletion}/email-code"));
        var none = Array.Empty<object>();
        await AssertStatus(BadRequest, account.Browser.Post(Deletion, new { password = Password, organisations = none }));
        await AssertStatus(BadRequest, account.Browser.Post(Deletion, new { password = Password, code = "AAAA-AAAA-AAAA", organisations = none }));

        var code = account.RecoveryCodes[0];
        await Delete(account);
        Assert.Contains("\"mfaRequired\":true", await AssertStatus(Ok, Login(account.Browser, account.User)));
        await AssertStatus(BadRequest, account.Browser.Post("/api/Auth/login/mfa", new { code }));
        Assert.DoesNotContain("restoreToken", account.Browser.Cookies.Keys);
    }

    [MySqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_a_password_only_a_google_confirmation_for_deletion_counts(bool hasMfa)
    {
        var account = await CreateAccount(hasPassword: false, hasMfa: hasMfa);
        await AssertStatus(BadRequest, account.Browser.Post($"{Deletion}/email-code"));
        string? Code() => hasMfa ? account.UseRecoveryCode() : null;
        var none = Array.Empty<object>();

        await AssertStatus(BadRequest, account.Browser.Post(Deletion, new { code = Code(), organisations = none }));
        await Confirm(account.Browser, account.Profile!, hasMfa ? "MfaDisable" : "MfaSetup");
        await AssertStatus(BadRequest, account.Browser.Post(Deletion, new { code = Code(), organisations = none }));
        await Confirm(account.Browser, account.Profile!, "AccountDelete");
        if (hasMfa)
            await AssertStatus(BadRequest, account.Browser.Post(Deletion, new { organisations = none }));
        Assert.Null((await Reload(account.User)).DeactivatedAt);
    }

    [MySqlFact]
    public async Task Deleting_is_limited_to_three_times_an_hour()
    {
        var account = await CreateAccount();
        StopClock();
        for (var i = 0; i < 3; i++)
        {
            await Delete(account);
            account = await Restore(account);
        }
        var body = await ConfirmDeletion(account);
        await AssertStatus(HttpStatusCode.TooManyRequests, account.Browser.Post(Deletion, body));
        Assert.Null((await Reload(account.User)).DeactivatedAt);

        MoveClock(TimeSpan.FromMinutes(61));
        await AssertStatus(Ok, account.Browser.Post(Deletion, body)); // The refusal did not use up the code.
    }

    [MySqlFact]
    public async Task Choices_that_do_not_match_the_current_state_are_refused_and_change_nothing()
    {
        var account = await CreateAccount();
        var (member, _) = await SignInNew();
        var (stranger, _) = await SignInNew();
        var (gone, _) = await SignInNew();
        await SetDeactivated(gone);
        var id = await CreateOrganisation(account.User, "Public", (member, Participant), (gone, Manager));
        var foreign = await CreateOrganisation(member, "Public", (account.User, Manager));

        var preview = Assert.Single((await Preview(account.Browser)).GetProperty("organisations").EnumerateArray());
        Assert.Equal((id, 1, JsonValueKind.Null), (preview.GetProperty("organisationId").GetInt32(), preview.GetProperty("otherMembersCount").GetInt32(), preview.GetProperty("firstCandidate").ValueKind));

        foreach (var choices in new object?[][]
        {
            [], [null], [Choice(id)], [Choice(id, stranger)], [Choice(id, gone, true)], [Choice(id, account.User, true)],
            [Choice(foreign, acceptsDeletion: true)], [Choice(id, member), Choice(foreign, acceptsDeletion: true)], [Choice(id, member), Choice(id, member)]
        })
            await AssertStatus(Conflict, account.Browser.Post(Deletion, new { password = Password, code = "AAAAAAAA", organisations = choices }));

        Assert.Null((await Reload(account.User)).DeactivatedAt);
        Assert.Empty(await OffersOf(id));
        await Delete(account, Choice(id, member));
        await AssertOffers(id, (member, OwnershipOfferStatus.Pending));
    }

    private Task SetDeactivated(User user) => Api.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id)
        .ExecuteUpdateAsync(s => s.SetProperty(u => u.DeactivatedAt, DateTime.UtcNow).SetProperty(u => u.DeletionDueAt, DateTime.UtcNow.AddDays(30))));
    #endregion

    #region Sessions
    [MySqlFact]
    public async Task Neither_an_old_session_nor_the_restore_confirmation_opens_a_protected_endpoint()
    {
        await SignInNew(role: Roles.Admin);
        var account = await CreateAccount(Roles.Admin);
        await Delete(account);
        var restore = (await LogInToRestore(account)).Cookies["restoreToken"];

        // Not even a session with the current version, so the check does not depend on the version alone.
        using var scope = Api.Services.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateToken(await Reload(account.User));

        foreach (var row in MfaApiTests.ProtectedEndpoints)
        {
            var (method, url) = (new HttpMethod((string)row[0]), (string)row[1]);
            foreach (var (cookie, token) in new[] { ("authToken", session), ("authToken", restore), ("restoreToken", restore) })
            {
                var browser = new Browser(Api);
                browser.Cookies[cookie] = token;
                await AssertStatus(Unauthorized, browser.Send(method, url, Body(method, url)));
            }
            await AssertStatus(Unauthorized, new Browser(Api).Send(method, url, Body(method, url), bearer: restore));
        }
        static object? Body(HttpMethod method, string url) => method == HttpMethod.Get ? null
            : url.EndsWith("/logo") ? new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "logo.png" } } : new { };

        var asSession = new Browser(Api);
        asSession.Cookies["authToken"] = session;
        Assert.Contains("\"username\":null", await AssertStatus(Ok, asSession.Get("/api/Auth/me")));
    }

    [MySqlFact]
    public async Task Only_the_confirmation_of_a_login_restores_and_only_once()
    {
        var account = await CreateAccount(hasMfa: true);
        var session = account.Browser.Cookies["authToken"];
        await Delete(account);

        await AssertStatus(Unauthorized, new Browser(Api).Get(RestoreUrl));
        var waiting = new Browser(Api);
        await Login(waiting, account.User);
        foreach (var token in new[] { session, waiting.Cookies["mfaToken"], "nonsense" })
        {
            var forged = new Browser(Api);
            forged.Cookies["restoreToken"] = token;
            await AssertStatus(Unauthorized, forged.Get(RestoreUrl));
            forged.Cookies["restoreToken"] = token;
            await AssertStatus(Unauthorized, forged.Post(RestoreUrl));
            Assert.DoesNotContain("restoreToken", forged.Cookies.Keys);
        }

        var browser = await LogInToRestore(account);
        var copy = browser.Copy();
        Assert.All(browser.LastSetCookies.Where(c => c.StartsWith("restoreToken=ey") || c.StartsWith("restoreToken=C")), c => Assert.Contains("httponly", c));
        await AssertStatus(Ok, browser.Post(RestoreUrl));
        await AssertStatus(Unauthorized, copy.Post(RestoreUrl));
        // Also not after the account is deleted again.
        await Delete(account with { Browser = browser });
        copy = browser.Copy();
        await AssertStatus(Unauthorized, copy.Post(RestoreUrl));
        Assert.NotNull((await Reload(account.User)).DeactivatedAt);
    }

    [MySqlFact]
    public async Task The_restore_cookie_is_hidden_from_scripts_and_other_sites()
    {
        var account = await CreateAccount();
        await Delete(account);
        var browser = new Browser(Api);
        var answer = await AssertStatus(Ok, Login(browser, account.User));

        Assert.DoesNotContain(browser.Cookies["restoreToken"], answer);
        var cookie = Assert.Single(browser.LastSetCookies, c => c.StartsWith("restoreToken="));
        foreach (var part in new[] { "httponly", "secure", "samesite=strict", "path=/api/Auth" })
            Assert.Contains(part, cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await GetAudit(account.User, AuditAction.AccountRestored));
    }

    [MySqlFact]
    public async Task The_restore_confirmation_is_valid_for_ten_minutes()
    {
        var account = await CreateAccount();
        StopClock();
        await Delete(account);
        var browser = await LogInToRestore(account);

        MoveClock(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        await AssertStatus(Ok, browser.Get(RestoreUrl));
        MoveClock(TimeSpan.FromSeconds(1));
        await AssertStatus(Unauthorized, browser.Copy().Get(RestoreUrl));
        await AssertStatus(Unauthorized, browser.Post(RestoreUrl));
        Assert.NotNull((await Reload(account.User)).DeactivatedAt);
    }
    #endregion

    #region What others can learn
    [MySqlFact]
    public async Task Nobody_without_the_password_learns_that_an_account_waits_for_deletion()
    {
        var existing = await CreateWithPassword();
        var account = await CreateAccount();
        await Delete(account);
        var user = account.User;

        Assert.Equal(await AssertStatus(Unauthorized, Login(new Browser(Api), existing, "wrong-password")),
            await AssertStatus(Unauthorized, Login(new Browser(Api), user, "wrong-password")));

        Task<HttpResponseMessage> Register(string username, string email) => new Browser(Api).Post("/api/Auth/register",
            new { name = "Ana", surname = "Anic", username, email, password = "password1" });
        Assert.Equal(await AssertStatus(BadRequest, Register(existing.Username, "free1@example.test")), await AssertStatus(BadRequest, Register(user.Username, "free2@example.test")));
        Assert.Equal(await AssertStatus(Ok, Register(NewName(), existing.Email)), await AssertStatus(Ok, Register(NewName(), user.Email)));
        // As for every existing account, the registration is stored, but its code is never sent.
        foreach (var email in new[] { existing.Email, user.Email })
        {
            Assert.Equal(1, await Query(db => db.PendingUserRegistrations.CountAsync(r => r.Email == email)));
            Assert.DoesNotContain(Api.Email.Sent, e => e.To == email && e.Subject.Contains("erif"));
        }
    }

    [MySqlFact]
    public async Task A_password_reset_works_but_does_not_restore_the_account()
    {
        var account = await CreateAccount();
        await Delete(account);
        var waiting = await LogInToRestore(account);

        await AssertStatus(Ok, new Browser(Api).Post("/api/Auth/forgot-password", new { email = account.User.Email }));
        var body = await Api.Email.WaitForSubjectAsync(account.User.Email, "Reset your Voyra password");
        var code = System.Text.RegularExpressions.Regex.Match(body, ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;
        await AssertStatus(Ok, new Browser(Api).Post("/api/Auth/reset-password", new { email = account.User.Email, code, newPassword = "new-password1" }));

        Assert.NotNull((await Reload(account.User)).DeactivatedAt);
        await AssertStatus(Unauthorized, waiting.Post(RestoreUrl)); // Proven with the old password.
        await AssertStatus(Unauthorized, Login(new Browser(Api), account.User));
        var browser = new Browser(Api);
        await AssertStatus(Ok, Login(browser, account.User, "new-password1"));
        await AssertStatus(Ok, browser.Post(RestoreUrl));
        Assert.Null((await Reload(account.User)).DeactivatedAt);
    }

    [MySqlFact]
    public async Task Google_with_the_same_email_needs_the_password_and_is_not_connected_to_a_deleted_account()
    {
        var account = await CreateAccount();
        await Delete(account);
        var browser = await Google(GoogleProfile.New() with { Email = account.User.Email });
        await AssertStep("EnterPassword", browser);
        await AssertStatus(BadRequest, browser.Post($"{Auth}/link", new { password = "wrong-password" }));
        Assert.DoesNotContain("restoreToken", browser.Cookies.Keys);

        Assert.Contains("\"restoreRequired\":true", await AssertStatus(Ok, browser.Post($"{Auth}/link", new { password = Password })));
        Assert.DoesNotContain("authToken", browser.Cookies.Keys);
        Assert.Null((await Reload(account.User)).GoogleSubject);
        await AssertStatus(Ok, browser.Post(RestoreUrl));
        Assert.Null((await Reload(account.User)).DeactivatedAt);
    }

    [MySqlFact]
    public async Task A_deleted_user_is_shown_and_counted_nowhere()
    {
        await SignInNew(role: Roles.Admin);
        var (owner, ownerBrowser) = await SignInNew(hasMfa: true);
        var (visible, _) = await SignInNew();
        var account = await CreateAccount(Roles.Admin);
        var type = NewName();
        // The top lists are limited, so organisations of the other tests must not fill them.
        await Api.WithDbAsync(db => db.Organisations.ExecuteUpdateAsync(s => s.SetProperty(o => o.Visibility, OrganisationVisibility.Private)));
        // Two members against two, until one of them deletes the account.
        var first = await CreateOrganisation(owner, "Public", (account.User, Participant));
        var second = await CreateOrganisation(owner, "Public", (visible, Participant));
        await Api.WithDbAsync(db => db.Organisations.Where(o => o.Id == first || o.Id == second).ExecuteUpdateAsync(s => s
            .SetProperty(o => o.Type, type).SetProperty(o => o.Latitude, 10.0).SetProperty(o => o.Longitude, 20.0)));
        var (_, adminBrowser) = await SignInNew(role: Roles.Admin);

        async Task<string> Everything()
        {
            var texts = new List<string>();
            foreach (var url in new[] { $"/api/Organisation/{first}/members", $"/api/Organisation/{first}" })
                texts.Add(await AssertStatus(Ok, ownerBrowser.Get(url)));
            texts.Add(await AssertStatus(Ok, adminBrowser.Get("/api/Admin/accounts-without-mfa")));
            return string.Concat(texts);
        }
        async Task<Dictionary<int, int>> Counts(string url)
        {
            var json = JsonDocument.Parse(await AssertStatus(Ok, ownerBrowser.Get(url))).RootElement;
            var items = json.ValueKind == JsonValueKind.Array ? json : json.GetProperty("items");
            return items.EnumerateArray().Where(o => Id(o) == first || Id(o) == second).ToDictionary(Id, o =>
                (o.TryGetProperty("membersCount", out var count) ? count : o.GetProperty("memberCount")).GetInt32());
            static int Id(JsonElement o) => (o.TryGetProperty("id", out var id) ? id : o.GetProperty("organisationId")).GetInt32();
        }
        string[] lists = [$"/api/Organisation?type={type}", "/api/Organisation/top?count=50", "/api/Organisation/top?latitude=10&longitude=20&count=50", "/api/Organisation/joined", "/api/Organisation/owned"];

        Assert.Contains(account.User.Username, await Everything());
        foreach (var url in lists)
            Assert.Equal((2, 2), (await Counts(url) is var c ? (c[first], c[second]) : default));

        await Delete(account);

        Assert.DoesNotContain(account.User.Username, await Everything());
        Assert.Equal(1, (await Details(ownerBrowser, first)).GetProperty("membersCount").GetInt32());
        Assert.Contains("\"totalCount\":1", await AssertStatus(Ok, ownerBrowser.Get($"/api/Organisation/{first}/members")));
        foreach (var url in lists)
            Assert.Equal((1, 2), (await Counts(url) is var c ? (c[first], c[second]) : default));
        // Sorted by popularity.
        Assert.Equal([second, first], (await Counts("/api/Organisation/top?count=50")).Keys);

        // The owner cannot do anything with the hidden member.
        await AssertStatus(Conflict, ownerBrowser.Send(HttpMethod.Put, $"/api/Organisation/{first}/members/{account.User.Id}/role", new { role = "Guide" }));
        await AssertStatus(Conflict, ownerBrowser.Post($"/api/Organisation/{first}/promote/{account.User.Id}"));

        await Restore(account);
        Assert.Contains(account.User.Username, await Everything());
    }
    #endregion

    #region Restoring
    [MySqlFact]
    public async Task Restoring_works_until_the_last_moment_and_then_the_account_does_not_exist()
    {
        var early = await CreateAccount();
        var late = await CreateAccount();
        var google = await CreateAccount(hasPassword: false);
        StopClock();
        foreach (var account in new[] { early, late, google })
            await Delete(account);

        MoveClock(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));
        await Restore(early);
        var lateBrowser = await LogInToRestore(late);

        MoveClock(TimeSpan.FromSeconds(1)); // The job has not run yet.
        await AssertStatus(Unauthorized, lateBrowser.Post(RestoreUrl));
        Assert.Equal(await AssertStatus(Unauthorized, new Browser(Api).Post("/api/Auth/login", new { username = "nobody-at-all", password = Password })),
            await AssertStatus(Unauthorized, Login(new Browser(Api), late.User)));
        await AssertError("being deleted", await Google(google.Profile!));
        Assert.NotNull((await Reload(late.User)).DeactivatedAt);
        Assert.Null((await Reload(early.User)).DeactivatedAt);
    }

    [MySqlFact]
    public async Task Only_memberships_that_still_exist_are_valid_after_restoring()
    {
        var account = await CreateAccount();
        var (owner, ownerBrowser) = await SignInNew(hasMfa: true);
        var kept = await CreateOrganisation(owner, "Private", (account.User, OrganisationMemberRole.Guide));
        var removed = await CreateOrganisation(owner, "Private", (account.User, Participant));
        var gone = await CreateOrganisation(owner, "Private", (account.User, Participant));
        await Delete(account);
        await AssertStatus(Ok, ownerBrowser.Send(HttpMethod.Delete, $"/api/Organisation/{removed}/members/{account.User.Id}", null));
        await AssertStatus(HttpStatusCode.NoContent, ownerBrowser.Send(HttpMethod.Delete, $"/api/Organisation/{gone}", null));

        account = await Restore(account);

        Assert.Equal("Guide", (await Details(account.Browser, kept)).GetProperty("myRole").GetString());
        await AssertStatus(HttpStatusCode.NotFound, account.Browser.Get($"/api/Organisation/{removed}"));
        Assert.Equal(1, JsonDocument.Parse(await AssertStatus(Ok, account.Browser.Get("/api/Organisation/joined"))).RootElement.GetArrayLength());
    }
    #endregion

    #region Administrators
    private Task RemoveAdmins() => Api.WithDbAsync(db => db.Users.Where(u => u.Role == Roles.Admin).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, Roles.User)));

    [MySqlFact]
    public async Task The_last_active_administrator_cannot_be_deleted()
    {
        await RemoveAdmins();
        var first = await CreateAccount(Roles.Admin);
        var second = await CreateAccount(Roles.Admin);
        await Delete(first);

        // The first one still exists, but a deleted administrator does not count.
        Assert.True((await Preview(second.Browser)).GetProperty("isLastAdministrator").GetBoolean());
        Assert.Contains("only administrator", await AssertStatus(Conflict, second.Browser.Post(Deletion, await ConfirmDeletion(second))));
        Assert.Null((await Reload(second.User)).DeactivatedAt);

        await Restore(first);
        await Delete(second);
    }

    [MySqlFact]
    public async Task Two_administrators_who_delete_their_accounts_at_once_cannot_both_succeed()
    {
        for (var round = 0; round < 4; round++)
        {
            await RemoveAdmins();
            TestAccount[] admins = [await CreateAccount(Roles.Admin), await CreateAccount(Roles.Admin)];
            var bodies = new[] { await ConfirmDeletion(admins[0]), await ConfirmDeletion(admins[1]) };

            var responses = await Task.WhenAll(admins.Select((a, i) => Task.Run(() => a.Browser.Post(Deletion, bodies[i]))));

            Assert.Equal([Ok, Conflict], responses.Select(r => r.StatusCode).Order());
            Assert.Equal(1, await Query(db => db.Users.CountAsync(u => u.Role == Roles.Admin && u.DeactivatedAt == null)));
        }
    }
    #endregion

    #region Organisations of an account that is being deleted
    private static object NewOrganisation() => new { organisationName = "New", organisationDescription = "About", organisationLogo = "", visibility = "Public", type = "Hiking", subscriptionType = "Free" };

    [MySqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_request_that_started_before_the_deletion_neither_creates_nor_joins(bool isCreating)
    {
        var (owner, _) = await SignInNew();
        var (user, browser) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner);

        Task<HttpResponseMessage> request = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {user.Id} FOR UPDATE");
            request = Task.Run(() => isCreating ? browser.Post("/api/Organisation", NewOrganisation()) : browser.Post($"/api/Organisation/{id}/join"));
            await WaitForBlockedRequest(db);
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.DeactivatedAt, DateTime.UtcNow).SetProperty(u => u.DeletionDueAt, DateTime.UtcNow.AddDays(30)));
            await transaction.CommitAsync();
        });

        await AssertStatus(HttpStatusCode.Forbidden, request);
        Assert.Equal(0, await Query(db => db.OrganisationMembers.CountAsync(m => m.MemberId == user.Id)));
        Assert.Equal(0, await Query(db => db.Organisations.CountAsync(o => o.OwnerId == user.Id)));
    }

    [MySqlFact]
    public async Task Creating_and_joining_at_the_moment_of_deletion_leaves_nothing_unexpected()
    {
        var (owner, _) = await SignInNew();
        for (var round = 0; round < 4; round++)
        {
            var id = await CreateOrganisation(owner);
            var account = await CreateAccount(hasMfa: true);
            var body = await ConfirmDeletion(account);
            var other = account.Browser.Copy();

            var (create, join, delete) = (Task.Run(() => other.Copy().Post("/api/Organisation", NewOrganisation())),
                Task.Run(() => other.Copy().Post($"/api/Organisation/{id}/join")), Task.Run(() => account.Browser.Post(Deletion, body)));
            var responses = await Task.WhenAll(create, join, delete);

            Assert.All(responses, r => Assert.True((int)r.StatusCode < 500));
            var created = create.Result.IsSuccessStatusCode;
            // Whoever is first wins: an organisation that the user has not decided about stops the deletion.
            Assert.Equal(created ? Conflict : Ok, delete.Result.StatusCode);
            Assert.Equal(created, (await Reload(account.User)).DeactivatedAt == null);
            Assert.Equal(created ? 1 : 0, await Query(db => db.Organisations.CountAsync(o => o.OwnerId == account.User.Id)));
        }
    }
    #endregion
}
