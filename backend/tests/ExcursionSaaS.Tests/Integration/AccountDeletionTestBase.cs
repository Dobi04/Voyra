using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Maintenance;
using ExcursionSaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.Json;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>
/// Steps that the tests of account deletion share. Every class that uses it has its own API and database, so moving
/// the clock and running the maintenance job cannot affect other tests.
/// </summary>
public abstract class AccountDeletionTestBase(ApiFactory api) : GoogleTestBase(api), IDisposable
{
    protected const string Deletion = "/api/Account/deletion";
    protected const string RestoreUrl = "/api/Auth/restore";
    protected const string Offers = "/api/Organisation/offers";
    protected const OrganisationMemberRole Manager = OrganisationMemberRole.Manager;
    protected const OrganisationMemberRole Participant = OrganisationMemberRole.Participant;

    protected sealed record TestAccount(User User, Browser Browser, GoogleProfile? Profile, List<string> RecoveryCodes)
    {
        public bool HasPassword => Profile == null;
        public bool HasMfa => RecoveryCodes.Count > 0;

        public string UseRecoveryCode()
        {
            var code = RecoveryCodes[0];
            RecoveryCodes.RemoveAt(0);
            return code;
        }
    }

    public void Dispose() => Api.Clock.StoppedAt = null;

    #region Time
    /// <summary>Stops the clock at a whole second, which the database stores exactly.</summary>
    protected DateTime StopClock()
    {
        var now = DateTime.UtcNow;
        return (Api.Clock.StoppedAt = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, DateTimeKind.Utc)).Value;
    }

    protected void MoveClock(TimeSpan time) => Api.Clock.StoppedAt += time;

    /// <summary>Waits until a request stops at a row that the test has locked. Other databases are not counted.</summary>
    protected static async Task WaitForBlockedRequest(AppDbContext db, int count = 1)
    {
        for (var i = 0; i < 200; i++)
        {
            var waiting = await db.Database.SqlQuery<long>(
                $"SELECT COUNT(DISTINCT THREAD_ID) AS `Value` FROM performance_schema.data_locks WHERE LOCK_STATUS = 'WAITING' AND OBJECT_SCHEMA = DATABASE()").SingleAsync();
            if (waiting >= count) return;
            await Task.Delay(50);
        }
        throw new TimeoutException($"{count} requests did not reach the locked row.");
    }

    protected Task RunJob() => Api.Services.GetRequiredService<AccountMaintenanceJob>().RunOnceAsync();
    #endregion

    #region Accounts
    protected async Task<TestAccount> CreateAccount(Roles role = Roles.User, bool hasPassword = true, bool hasMfa = false)
    {
        if (hasPassword)
        {
            var user = await CreateWithPassword(u => u.Role = role);
            var browser = await SignIn(user);
            return new TestAccount(user, browser, null, hasMfa ? (await TurnMfaOn(user, browser)).Codes : []);
        }

        var (created, session, profile) = await CreatePasswordless();
        if (role != Roles.User)
        {
            await Api.WithDbAsync(db => db.Users.Where(u => u.Id == created.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, role)));
            session = await Google(profile); // The session contains the role.
            created = await Reload(created);
        }
        if (!hasMfa)
            return new TestAccount(created, session, profile, []);

        await Confirm(session, profile, "MfaSetup");
        var code = await RequestCode(session, created, $"{Mfa}/setup/email-code", "start setting up two-factor");
        return new TestAccount(created, session, profile, (await FinishSetup(created, session, new { code })).Codes);
    }

    protected async Task<JsonElement> Preview(Browser browser) =>
        JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Get(Deletion))).RootElement;

    protected static object Choice(int organisationId, User? successor = null, bool acceptsDeletion = false) =>
        new { organisationId, successorId = successor?.Id, acceptsDeletion };

    /// <summary>Everything that the page would send. By default Voyra decides about every organisation.</summary>
    protected async Task<object> ConfirmDeletion(TestAccount account, params object[]? organisations)
    {
        if (organisations is null or [])
            organisations = (await Preview(account.Browser)).GetProperty("organisations").EnumerateArray()
                .Select(o => Choice(o.GetProperty("organisationId").GetInt32(), acceptsDeletion: true)).ToArray();

        if (!account.HasPassword)
            await Confirm(account.Browser, account.Profile!, "AccountDelete");
        string? code = null;
        if (account.HasMfa)
            code = account.UseRecoveryCode();
        else if (account.HasPassword)
        {
            // The wait between two codes is not what these tests are about.
            await Api.WithDbAsync(db => db.UserCodes.Where(c => c.UserId == account.User.Id).ExecuteDeleteAsync());
            Api.Email.LastBody.TryRemove(account.User.Email, out _);
            code = await RequestCode(account.Browser, account.User, $"{Deletion}/email-code", "delete your");
        }
        return new { password = account.HasPassword ? Password : null, code, organisations };
    }

    protected async Task Delete(TestAccount account, params object[] organisations) =>
        await AssertStatus(HttpStatusCode.OK, account.Browser.Post(Deletion, await ConfirmDeletion(account, organisations)));

    /// <summary>A correct login to a deleted account, with every step that it needs.</summary>
    protected async Task<Browser> LogInToRestore(TestAccount account)
    {
        Browser browser;
        if (account.HasPassword)
        {
            browser = new Browser(Api);
            var answer = await AssertStatus(HttpStatusCode.OK, Login(browser, account.User));
            Assert.Contains($"\"{(account.HasMfa ? "mfaRequired" : "restoreRequired")}\":true", answer);
        }
        else
        {
            browser = await Google(account.Profile!);
            await AssertStep(account.HasMfa ? "MfaRequired" : "RestoreRequired", browser);
        }

        if (account.HasMfa)
        {
            Assert.DoesNotContain("restoreToken", browser.Cookies.Keys);
            Assert.Contains("\"restoreRequired\":true", await AssertStatus(HttpStatusCode.OK, browser.Post("/api/Auth/login/mfa", new { code = account.UseRecoveryCode() })));
        }
        Assert.Contains("restoreToken", browser.Cookies.Keys);
        Assert.DoesNotContain("authToken", browser.Cookies.Keys);
        return browser;
    }

    protected async Task<TestAccount> Restore(TestAccount account)
    {
        var browser = await LogInToRestore(account);
        await AssertStatus(HttpStatusCode.OK, browser.Post(RestoreUrl));
        return account with { Browser = browser };
    }
    #endregion

    #region Organisations
    protected Task<List<OwnershipOffer>> OffersOf(int organisationId) =>
        Query(db => db.OwnershipOffers.Where(o => o.OrganisationId == organisationId).OrderBy(o => o.Id).ToListAsync());

    /// <summary>Everybody who has had an offer, with what became of it.</summary>
    protected async Task AssertOffers(int organisationId, params (User Candidate, OwnershipOfferStatus Status)[] expected) =>
        Assert.Equal(expected.Select(e => (e.Candidate.Id, e.Status)), (await OffersOf(organisationId)).Select(o => (o.CandidateId, o.Status)));

    protected async Task<int> PendingOffer(int organisationId) =>
        Assert.Single(await OffersOf(organisationId), o => o.Status == OwnershipOfferStatus.Pending).Id;

    protected static Task<HttpResponseMessage> Accept(Browser browser, int offerId) => browser.Post($"{Offers}/{offerId}/accept");
    protected static Task<HttpResponseMessage> Decline(Browser browser, int offerId) => browser.Post($"{Offers}/{offerId}/decline");

    protected async Task<JsonElement> Details(Browser browser, int id) =>
        JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Get($"/api/Organisation/{id}"))).RootElement;

    protected Task<int?> OwnerOf(int id) => Query(db => db.Organisations.Where(o => o.Id == id).Select(o => (int?)o.OwnerId).SingleOrDefaultAsync());

    /// <summary>Makes some members older than others. Without it, all of them join at almost the same moment.</summary>
    protected Task SetJoined(int id, User user, DateTime joinedAt) => Api.WithDbAsync(db => db.OrganisationMembers
        .Where(m => m.OrganisationId == id && m.MemberId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.JoinedAt, joinedAt)));

    protected Task<List<AuditLog>> OrganisationAudit(int id, AuditAction action) => Query(db => db.AuditLogs
        .Where(a => a.EntityName == "Organisation" && a.EntityId == id.ToString() && a.Action == action).OrderBy(a => a.Id).ToListAsync());

    protected async Task<AuditLog> AssertAudit(int id, AuditAction action, string causedBy, int count = 1)
    {
        var entries = await OrganisationAudit(id, action);
        Assert.Equal(count, entries.Count);
        Assert.Contains($"\"CausedBy\": \"{causedBy}\"", entries[^1].NewValues);
        return entries[^1];
    }
    #endregion
}
