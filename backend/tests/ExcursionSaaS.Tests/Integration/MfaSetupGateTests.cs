using ExcursionSaaS.API.Extensions;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using static ExcursionSaaS.Domain.Enums.Organisations.OwnershipOfferStatus;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Administrators and owners without MFA can only set it up. Managers and everybody else are not blocked.</summary>
public class MfaSetupGateTests(ApiFactory api) : AccountDeletionTestBase(api), IClassFixture<ApiFactory>
{
    private const HttpStatusCode Ok = HttpStatusCode.OK, NoContent = HttpStatusCode.NoContent, Conflict = HttpStatusCode.Conflict, Forbidden = HttpStatusCode.Forbidden;
    private const string Required = "\"mfaSetupRequired\":true", NotRequired = "\"mfaSetupRequired\":false";

    #region Every endpoint
    /// <summary>Everything that works before the setup, written out separately from the attribute. Everything else is refused.</summary>
    private static readonly string[] Allowed =
    [
        // The session, and signing in or out.
        "GET api/Auth/me", "POST api/Auth/logout", "POST api/Auth/login", "POST api/Auth/login/mfa",
        "POST api/Auth/register", "POST api/Auth/verify-email", "POST api/Auth/resend-code", "POST api/Auth/forgot-password", "POST api/Auth/reset-password",
        "GET api/Auth/google", "POST api/Auth/google/start", "GET api/Auth/google/callback", "GET api/Auth/google/result", "POST api/Auth/google/register", "POST api/Auth/google/link",
        // The setup, with the Google confirmation for accounts without a password.
        "GET api/Account/mfa", "POST api/Account/mfa/setup/email-code", "POST api/Account/mfa/setup", "POST api/Account/mfa/confirm", "POST api/Account/google/confirm",
        // Deleting and restoring the account.
        "GET api/Account/deletion", "POST api/Account/deletion/email-code", "POST api/Account/deletion", "GET api/Auth/restore", "POST api/Auth/restore"
    ];

    private List<(string Name, HttpMethod Method, string Url, bool IsAllowed)> Endpoints() =>
        Api.Services.GetRequiredService<EndpointDataSource>().Endpoints.Select(endpoint =>
        {
            var route = Assert.IsType<RouteEndpoint>(endpoint, exactMatch: false);
            var pattern = route.RoutePattern.RawText!.TrimStart('/');
            var method = Assert.Single(endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
            var url = "/" + Regex.Replace(pattern, @"\{(\w+)[^}]*\}", m => m.Groups[1].Value == "entityName" ? "User" : "999999999");
            return ($"{method} {pattern}", new HttpMethod(method), url, endpoint.Metadata.GetMetadata<AllowWithoutRequiredMfaAttribute>() != null);
        }).ToList();

    /// <summary>The endpoints that answer that MFA must be set up first. Every request has its own copy of the session.</summary>
    private static async Task<List<string>> Refused(Browser browser, IEnumerable<(string Name, HttpMethod Method, string Url, bool IsAllowed)> endpoints)
    {
        var refused = new List<string>();
        foreach (var (name, method, url, _) in endpoints)
        {
            object? body = method == HttpMethod.Get ? null
                : url.EndsWith("/logo") ? new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "logo.png" } } : new { };
            var response = await browser.Copy().Send(method, url, body);
            if (!(await response.Content.ReadAsStringAsync()).Contains(MfaSetupGate.Code)) continue;
            Assert.Equal(Forbidden, response.StatusCode);
            refused.Add(name);
        }
        return refused;
    }

    private async Task<(User User, Browser Browser)> SignInBlocked(string who)
    {
        var (_, user) = await Api.SignInAsync(who == "Admin" ? Roles.Admin : Roles.User, hasMfa: false);
        if (who == "Owner") await CreateOrganisation(user);
        return (user, SessionOf(user));
    }

    private Browser SessionOf(User user)
    {
        using var scope = Api.Services.CreateScope();
        var browser = new Browser(Api);
        browser.Cookies["authToken"] = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateToken(user);
        return browser;
    }

    [MySqlTheory]
    [InlineData("Admin")]
    [InlineData("Owner")]
    public async Task Without_mfa_every_endpoint_except_the_listed_ones_is_refused_and_with_it_none(string who)
    {
        var endpoints = Endpoints();
        Assert.True(endpoints.Count > 40);
        var (user, browser) = await SignInBlocked(who);

        var refused = await Refused(browser, endpoints);

        // A new endpoint is refused by itself. If it is needed for the setup, add it to the list above too.
        Assert.Equal(Allowed.Order(), endpoints.Select(e => e.Name).Except(refused).Order());
        Assert.Equal(Allowed.Order(), endpoints.Where(e => e.IsAllowed).Select(e => e.Name).Order());

        await SetMfa(user, true);
        Assert.Empty(await Refused(browser, endpoints)); // The same session.
    }

    [MySqlTheory]
    [InlineData("visitor")]
    [InlineData("user")]
    [InlineData("Manager")]
    public async Task Nobody_else_is_blocked(string who)
    {
        var (user, browser) = await SignInNew();
        if (who == "visitor") browser = new Browser(Api);
        if (who == "Manager")
        {
            var (owner, _) = await SignInNew(hasMfa: true);
            await CreateOrganisation(owner, "Public", (user, Manager));
        }
        Assert.Empty(await Refused(browser, Endpoints()));
        Assert.Contains(NotRequired, await AssertStatus(Ok, browser.Get("/api/Auth/me")));
    }

    [MySqlFact]
    public async Task The_refusal_says_what_to_do_and_changes_nothing()
    {
        var (user, browser) = await SignInBlocked("Owner");
        var id = await Query(db => db.Organisations.Where(o => o.OwnerId == user.Id).Select(o => o.Id).SingleAsync());

        var body = JsonDocument.Parse(await AssertStatus(Forbidden, browser.Send(HttpMethod.Delete, $"/api/Organisation/{id}", null))).RootElement;

        Assert.Equal("MfaSetupRequired", body.GetProperty("code").GetString());
        Assert.Contains("two-factor authentication", body.GetProperty("message").GetString());
        Assert.Equal(user.Id, await OwnerOf(id));
    }
    #endregion

    #region Setup
    [MySqlTheory]
    [InlineData("Admin", true)]
    [InlineData("Admin", false)]
    [InlineData("Owner", true)]
    [InlineData("Owner", false)]
    public async Task After_any_login_only_the_setup_opens_the_application_in_the_same_session(string who, bool hasPassword)
    {
        var account = await CreateAccount(who == "Admin" ? Roles.Admin : Roles.User, hasPassword);
        if (who == "Owner") await CreateOrganisation(account.User);
        // A new login, with a password or with Google.
        var browser = hasPassword ? await SignIn(account.User) : await Google(account.Profile!);
        Assert.Contains(Required, await AssertStatus(Ok, browser.Get("/api/Auth/me")));
        await AssertStatus(Forbidden, browser.Get("/api/Account"));

        List<string> codes;
        if (hasPassword) (_, codes) = await TurnMfaOn(account.User, browser);
        else
        {
            await Confirm(browser, account.Profile!, "MfaSetup");
            var code = await RequestCode(browser, account.User, $"{Mfa}/setup/email-code", "start setting up two-factor");
            (_, codes) = await FinishSetup(account.User, browser, new { code });
        }

        Assert.Contains(NotRequired, await AssertStatus(Ok, browser.Get("/api/Auth/me")));
        await AssertStatus(Ok, browser.Get("/api/Account"));
        await AssertStatus(Ok, browser.Get(who == "Admin" ? "/api/AuditLog" : "/api/Organisation/owned"));

        // MFA cannot be turned off, but the recovery codes and the app can be replaced.
        async Task<object> Proof(string action)
        {
            if (!hasPassword) await Confirm(browser, account.Profile!, action);
            var code = codes[0];
            codes.RemoveAt(0);
            return hasPassword ? new { password = Password, code } : new { code };
        }
        await AssertStatus(Forbidden, browser.Post($"{Mfa}/disable", await Proof("MfaDisable")));
        Assert.NotNull((await Reload(account.User)).MfaEnabledAt);
        var setup = JsonDocument.Parse(await AssertStatus(Ok, browser.Post($"{Mfa}/replace", await Proof("MfaReplaceApp")))).RootElement;
        await AssertStatus(Ok, browser.Post($"{Mfa}/confirm", new { code = AppCode(setup.GetProperty("manualKey").GetString()!) }));
        await AssertStatus(Ok, browser.Post($"{Mfa}/recovery-codes", await Proof("MfaNewRecoveryCodes")));
        await AssertStatus(Ok, browser.Get("/api/Account"));
    }

    [MySqlFact]
    public async Task A_blocked_account_can_sign_out()
    {
        var (_, browser) = await SignInBlocked("Admin");
        await AssertStatus(Ok, browser.Post("/api/Auth/logout"));
        Assert.DoesNotContain("authToken", browser.Cookies.Keys);
        Assert.Contains("\"username\":null", await AssertStatus(Ok, browser.Get("/api/Auth/me")));
    }

    /// <summary>The hash was made with the command from docs/authentication.md.</summary>
    [MySqlFact]
    public async Task The_documented_statement_replaces_the_email_but_neither_the_password_nor_the_app()
    {
        const string code = "VUEVCFKC", hash = "$2y$11$gq4cH66BfK9eGrVe5kcl8upNbwESGIZkDbMb8nQbL2B.az8jJnzQi";
        var statement = ReadDocumentedStatement();
        Task<int> Run(User user) => Query(db => db.Database.ExecuteSqlRawAsync(statement.Replace("their-username", user.Username).Replace("the-hash", hash)));
        var account = await CreateAccount(Roles.Admin);
        var (user, browser) = (account.User, account.Browser);

        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = Password, code }));
        Assert.True(await Run(user) > 0); // Without an earlier code.
        await RequestAnotherCode(browser, user);
        Assert.True(await Run(user) > 0); // And instead of one.
        await AssertStatus(HttpStatusCode.BadRequest, browser.Post($"{Mfa}/setup", new { password = "wrong-password", code }));
        await FinishSetup(user, browser, new { password = Password, code });

        await AssertStatus(Ok, browser.Get("/api/Account"));
        Assert.Equal(0, await Query(db => db.UserCodes.CountAsync(c => c.UserId == user.Id && c.Purpose == UserCodePurpose.MfaSetup)));
        Assert.Equal(0, await Run(user)); // MFA is already on.
    }

    private async Task RequestAnotherCode(Browser browser, User user)
    {
        await Api.WithDbAsync(db => db.UserCodes.Where(c => c.UserId == user.Id).ExecuteDeleteAsync());
        await AssertStatus(Ok, browser.Post($"{Mfa}/setup/email-code"));
    }

    private static string ReadDocumentedStatement()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "docs", "authentication.md")))
            folder = folder.Parent ?? throw new FileNotFoundException("docs/authentication.md was not found.");
        var match = Regex.Match(File.ReadAllText(Path.Combine(folder.FullName, "docs", "authentication.md")),
            @"MfaSetupGateTests runs exactly this statement.*?```sql\s(.*?)```", RegexOptions.Singleline);
        Assert.True(match.Success);
        return match.Groups[1].Value;
    }
    #endregion

    #region Changes during an open session
    [MySqlFact]
    public async Task Becoming_an_owner_blocks_an_open_session_and_losing_the_last_organisation_ends_it()
    {
        var (other, _) = await SignInNew(hasMfa: true);
        var (user, browser) = await SignInNew();
        int[] organisations = [await CreateOrganisation(other), await CreateOrganisation(other)];
        // Only the owner of the organisation decides, as after a change directly in the database.
        Task SetOwner(int id, User owner) => Api.WithDbAsync(db => db.Organisations.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.OwnerId, owner.Id)));
        await AssertStatus(Ok, browser.Get("/api/Account"));

        foreach (var id in organisations) await SetOwner(id, user);
        await AssertStatus(Forbidden, browser.Get("/api/Account"));
        Assert.Contains(Required, await AssertStatus(Ok, browser.Get("/api/Auth/me")));

        await SetOwner(organisations[0], other);
        await AssertStatus(Forbidden, browser.Get("/api/Account")); // One is enough.
        await SetOwner(organisations[1], other);
        await AssertStatus(Ok, browser.Get("/api/Account"));
        Assert.Contains(NotRequired, await AssertStatus(Ok, browser.Get("/api/Auth/me")));
    }

    [MySqlFact]
    public async Task The_account_role_comes_from_the_database_not_from_the_token()
    {
        var (user, browser) = await SignInNew();
        Task SetRole(Roles role) => Api.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, role)));

        await SetRole(Roles.Admin);
        Assert.Contains("MfaSetupRequired", await AssertStatus(Forbidden, browser.Get("/api/AuditLog")));
        await SetMfa(user, true);
        await AssertStatus(Ok, browser.Get("/api/AuditLog"));

        // A session that started as an administrator, and lost the role together with the duty to have MFA.
        var admin = SessionOf(await Reload(user));
        await AssertStatus(Ok, admin.Get("/api/AuditLog"));
        await SetRole(Roles.User);
        await SetMfa(user, false);
        await AssertStatus(Ok, admin.Get("/api/Account"));
        Assert.DoesNotContain("MfaSetupRequired", await AssertStatus(Forbidden, admin.Get("/api/AuditLog")));
        await AssertStatus(Forbidden, admin.Get("/api/Admin/accounts-without-mfa"));
        Assert.Contains("\"role\":\"User\"", await AssertStatus(Ok, admin.Get("/api/Auth/me")));
    }
    #endregion

    #region Becoming an owner
    private static object NewOrganisation() => new { organisationName = "New", organisationDescription = "About", organisationLogo = "", visibility = "Public", type = "Hiking", subscriptionType = "Free" };

    [MySqlFact]
    public async Task Creating_an_organisation_needs_mfa_first()
    {
        var (user, browser) = await SignInNew();
        Assert.Contains("Turn it on", await AssertStatus(Conflict, browser.Post("/api/Organisation", NewOrganisation())));
        Assert.Equal(0, await Query(db => db.Organisations.CountAsync(o => o.OwnerId == user.Id)));

        await SetMfa(user, true);
        await AssertStatus(HttpStatusCode.Created, browser.Post("/api/Organisation", NewOrganisation()));
        await AssertStatus(Ok, browser.Get("/api/Organisation/owned"));
    }

    [MySqlFact]
    public async Task An_offered_transfer_can_be_accepted_only_after_turning_mfa_on()
    {
        var (owner, browser) = await SignInNew(hasMfa: true);
        var (next, nextBrowser) = await SignInNew();
        var (manager, _) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner, "Public", (next, Participant), (manager, Manager));

        // The owner does not learn that the member has no MFA.
        Assert.DoesNotContain("two-factor", await AssertStatus(Ok, browser.Post($"/api/Organisation/{id}/promote/{next.Id}")));
        Assert.Contains("two-factor", await Api.Email.WaitForSubjectAsync(next.Email, "An organisation is offered to you"));
        var offer = await PendingOffer(id);
        Assert.Contains("then accept", await AssertStatus(Conflict, Accept(nextBrowser, offer)));
        Assert.Equal((owner.Id, OrganisationMemberRole.Owner, Participant), (await OwnerOf(id), await RoleOf(id, owner), await RoleOf(id, next)));
        await AssertOffers(id, (next, Pending));
        Assert.Empty(await OrganisationAudit(id, AuditAction.OwnershipTransferred));
        await AssertStatus(Ok, nextBrowser.Get("/api/Account"));

        await SetMfa(next, true);
        await AssertStatus(NoContent, Accept(nextBrowser, offer));
        Assert.Equal(next.Id, await OwnerOf(id));
        Assert.Contains(NotRequired, await AssertStatus(Ok, nextBrowser.Get("/api/Auth/me")));
    }

    [MySqlFact]
    public async Task An_offered_transfer_can_be_declined_without_mfa()
    {
        var (owner, browser) = await SignInNew(hasMfa: true);
        var (next, nextBrowser) = await SignInNew();
        var id = await CreateOrganisation(owner, "Public", (next, Participant));
        await AssertStatus(Ok, browser.Post($"/api/Organisation/{id}/promote/{next.Id}"));

        await AssertStatus(NoContent, Decline(nextBrowser, await PendingOffer(id)));

        await AssertOffers(id, (next, Declined));
        Assert.Equal(owner.Id, await OwnerOf(id));
    }

    [MySqlFact]
    public async Task A_candidate_without_mfa_can_decline_at_once_but_accept_only_after_turning_it_on()
    {
        var owner = await CreateAccount(); // Without MFA: an owner can delete the account while blocked.
        var (first, firstBrowser) = await SignInNew();
        var (second, secondBrowser) = await SignInNew();
        var id = await CreateOrganisation(owner.User, "Public", (first, Manager), (second, Manager));
        await SetJoined(id, first, DateTime.UtcNow.AddYears(-1));
        await Delete(owner);
        Assert.Contains("two-factor", await Api.Email.WaitForSubjectAsync(first.Email, "An organisation needs a new owner"));

        var offer = await PendingOffer(id);
        Assert.Contains("then accept", await AssertStatus(Conflict, Accept(firstBrowser, offer)));
        await AssertOffers(id, (first, Pending)); // Still open, and nothing has moved on.
        Assert.Equal(owner.User.Id, await OwnerOf(id));

        await AssertStatus(NoContent, Decline(firstBrowser, offer));
        await AssertOffers(id, (first, Declined), (second, Pending));

        await SetMfa(second, true);
        await AssertStatus(NoContent, Accept(secondBrowser, await PendingOffer(id)));
        Assert.Equal(second.Id, await OwnerOf(id));
        await AssertStatus(Ok, secondBrowser.Get("/api/Organisation/owned"));
    }

    [MySqlTheory]
    [InlineData("create")]
    [InlineData("transfer")]
    [InlineData("accept")]
    public async Task Turning_mfa_off_at_the_same_moment_does_not_make_an_owner_without_it(string how)
    {
        var owner = await CreateAccount(hasMfa: true);
        var (user, browser) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner.User, "Public", (user, how == "accept" ? Manager : Participant));
        if (how == "accept") await Delete(owner);
        if (how == "transfer") await AssertStatus(Ok, owner.Browser.Post($"/api/Organisation/{id}/promote/{user.Id}"));
        var url = how switch { "create" => "/api/Organisation", _ => $"{Offers}/{await PendingOffer(id)}/accept" };

        Task<HttpResponseMessage> request = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {user.Id} FOR UPDATE");
            request = Task.Run(() => browser.Post(url, how == "create" ? NewOrganisation() : null));
            await WaitForBlockedRequest(db);
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaEnabledAt, (DateTime?)null));
            await transaction.CommitAsync();
        });

        await AssertStatus(Conflict, request);
        Assert.Equal(0, await Query(db => db.Organisations.CountAsync(o => o.OwnerId == user.Id)));
    }
    #endregion

    #region Lists
    [MySqlFact]
    public async Task The_lists_mark_only_the_own_role_that_waits_for_mfa()
    {
        var (owner, ownerBrowser) = await SignInNew(hasMfa: true);
        var (waiting, waitingBrowser) = await SignInNew();
        var (ready, readyBrowser) = await SignInNew(hasMfa: true);
        var type = NewName();
        var managed = await CreateOrganisation(owner, "Public", (waiting, Manager), (ready, Manager));
        var plain = await CreateOrganisation(owner, "Public", (waiting, Participant), (ready, Participant));
        await Api.WithDbAsync(db => db.Organisations.Where(o => o.Id != managed && o.Id != plain).ExecuteUpdateAsync(s => s.SetProperty(o => o.Visibility, OrganisationVisibility.Private)));
        await Api.WithDbAsync(db => db.Organisations.Where(o => o.Id == managed || o.Id == plain).ExecuteUpdateAsync(s => s
            .SetProperty(o => o.Type, type).SetProperty(o => o.Latitude, 10.0).SetProperty(o => o.Longitude, 20.0)));

        async Task<List<int>> Marked(Browser browser, string url)
        {
            var json = JsonDocument.Parse(await AssertStatus(Ok, browser.Get(url))).RootElement;
            var items = (json.ValueKind == JsonValueKind.Array ? json : json.GetProperty("items")).EnumerateArray().ToList();
            Assert.Equal(2, items.Count);
            return items.Where(o => o.GetProperty("isWaitingForMfa").GetBoolean())
                .Select(o => (o.TryGetProperty("id", out var id) ? id : o.GetProperty("organisationId")).GetInt32()).ToList();
        }
        string[] publicLists = [$"/api/Organisation?type={type}", "/api/Organisation/top?count=50", "/api/Organisation/top?latitude=10&longitude=20&count=50"];

        foreach (var url in publicLists.Append("/api/Organisation/joined"))
        {
            Assert.Equal([managed], await Marked(waitingBrowser, url));
            Assert.Empty(await Marked(readyBrowser, url));
            Assert.Empty(await Marked(ownerBrowser, url));
        }
        foreach (var url in publicLists) Assert.Empty(await Marked(new Browser(Api), url));

        await SetMfa(waiting, true);
        Assert.Empty(await Marked(waitingBrowser, publicLists[0]));
    }
    #endregion
}
