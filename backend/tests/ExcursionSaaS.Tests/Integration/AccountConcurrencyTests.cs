using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using Microsoft.EntityFrameworkCore;
using System.Net;
using static ExcursionSaaS.Domain.Enums.Organisations.OwnershipOfferStatus;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Requests at the same moment. Each result must be the same as if they had come one after another.</summary>
public class AccountConcurrencyTests(ApiFactory api) : AccountDeletionTestBase(api), IClassFixture<ApiFactory>
{
    private const HttpStatusCode Ok = HttpStatusCode.OK, NoContent = HttpStatusCode.NoContent, Conflict = HttpStatusCode.Conflict, Unauthorized = HttpStatusCode.Unauthorized;
    private const int Rounds = 5;

    private static Task<HttpResponseMessage[]> AtOnce(params Func<Task<HttpResponseMessage>>[] requests) =>
        Task.WhenAll(requests.Select(request => Task.Run(request)));

    private static readonly (TimeSpan First, TimeSpan Second)[] HeadStarts =
        [(TimeSpan.Zero, TimeSpan.Zero), (TimeSpan.Zero, TimeSpan.FromMilliseconds(15)), (TimeSpan.FromMilliseconds(15), TimeSpan.Zero), (TimeSpan.Zero, TimeSpan.FromMilliseconds(40)), (TimeSpan.FromMilliseconds(40), TimeSpan.Zero)];

    private static async Task<T> After<T>(TimeSpan delay, Func<Task<T>> action)
    {
        await Task.Delay(delay);
        return await action();
    }

    private async Task AssertOneOwner(int id, User expected, bool isSuspended)
    {
        var organisation = await Query(db => db.Organisations.Include(o => o.Members).Include(o => o.Owner).SingleAsync(o => o.Id == id));
        Assert.Equal(expected.Id, organisation.OwnerId);
        Assert.Equal(expected.Id, Assert.Single(organisation.Members, m => m.Role == OrganisationMemberRole.Owner).MemberId);
        Assert.Equal(isSuspended, organisation.Owner.DeactivatedAt != null);
    }

    [MySqlFact]
    public async Task Accepting_and_restoring_at_once_has_one_winner()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var owner = await CreateAccount();
            var (candidate, browser) = await SignInNew(hasMfa: true);
            var id = await CreateOrganisation(owner.User, "Public", (candidate, Manager));
            await Delete(owner);
            var (offerId, restore, delays) = (await PendingOffer(id), await LogInToRestore(owner), HeadStarts[round]);

            var responses = await AtOnce(() => After(delays.First, () => Accept(browser, offerId)), () => After(delays.Second, () => restore.Post(RestoreUrl)));

            Assert.Equal(Ok, responses[1].StatusCode); // The account is always restored.
            Assert.Contains(responses[0].StatusCode, new[] { NoContent, Conflict });
            var isAccepted = responses[0].StatusCode == NoContent;
            await AssertOneOwner(id, isAccepted ? candidate : owner.User, isSuspended: false);
            await AssertOffers(id, (candidate, isAccepted ? Accepted : Cancelled));
        }
    }

    [MySqlFact]
    public async Task An_acceptance_that_waits_for_the_restoring_is_refused_and_the_other_way_around()
    {
        foreach (var isRestoredFirst in new[] { true, false })
        {
            var owner = await CreateAccount();
            var (candidate, browser) = await SignInNew(hasMfa: true);
            var id = await CreateOrganisation(owner.User, "Public", (candidate, Manager));
            await Delete(owner);
            var (offerId, restore) = (await PendingOffer(id), await LogInToRestore(owner));
            Func<Task<HttpResponseMessage>> accept = () => Accept(browser, offerId), returnOwner = () => restore.Post(RestoreUrl);

            // Both stop at the same locked row, and MySQL lets them continue in the order in which they came.
            Task<HttpResponseMessage> first = null!, second = null!;
            await Api.WithDbAsync(async db =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `Organisation` WHERE `Id` = {id} FOR UPDATE");
                first = Task.Run(isRestoredFirst ? returnOwner : accept);
                await WaitForBlockedRequest(db);
                second = Task.Run(isRestoredFirst ? accept : returnOwner);
                await WaitForBlockedRequest(db, 2);
                await transaction.CommitAsync();
            });

            await AssertStatus(isRestoredFirst ? Ok : NoContent, first);
            await AssertStatus(isRestoredFirst ? Conflict : Ok, second);
            await AssertOneOwner(id, isRestoredFirst ? owner.User : candidate, isSuspended: false);
        }
    }

    [MySqlFact]
    public async Task Two_acceptances_of_one_offer_transfer_the_organisation_once()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var owner = await CreateAccount();
            var (candidate, browser) = await SignInNew(hasMfa: true);
            var id = await CreateOrganisation(owner.User, "Public", (candidate, Manager));
            await Delete(owner);
            var offerId = await PendingOffer(id);

            var responses = await AtOnce(() => Accept(browser.Copy(), offerId), () => Accept(browser.Copy(), offerId), () => Decline(browser.Copy(), offerId));

            var statuses = responses.Select(r => r.StatusCode).ToList();
            Assert.Equal((1, 2), (statuses.Count(s => s == NoContent), statuses.Count(s => s == Conflict)));
            var isAccepted = statuses[2] != NoContent;
            await AssertOneOwner(id, isAccepted ? candidate : owner.User, isSuspended: !isAccepted);
            Assert.Equal(isAccepted ? 1 : 0, (await OrganisationAudit(id, AuditAction.OwnershipTransferred)).Count);
        }
    }

    [MySqlFact]
    public async Task A_candidate_who_accepts_and_deletes_the_account_at_once_never_leaves_an_organisation_without_an_owner()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var owner = await CreateAccount();
            var candidate = await CreateAccount(hasMfa: true);
            var (next, _) = await SignInNew(hasMfa: true);
            var id = await CreateOrganisation(owner.User, "Public", (candidate.User, Manager), (next, Manager));
            await SetJoined(id, candidate.User, DateTime.UtcNow.AddYears(-1));
            await Delete(owner);
            var (offerId, body, other, delays) = (await PendingOffer(id), await ConfirmDeletion(candidate), candidate.Browser.Copy(), HeadStarts[round]);

            var responses = await AtOnce(() => After(delays.First, () => Accept(other, offerId)), () => After(delays.Second, () => candidate.Browser.Post(Deletion, body)));

            if (responses[0].StatusCode == NoContent)
            {
                // The candidate has not decided about the new organisation, so the deletion must be confirmed again.
                Assert.Equal(Conflict, responses[1].StatusCode);
                Assert.Null((await Reload(candidate.User)).DeactivatedAt);
                await AssertOneOwner(id, candidate.User, isSuspended: false);
            }
            else
            {
                Assert.Contains(responses[0].StatusCode, new[] { Conflict, Unauthorized });
                Assert.Equal(Ok, responses[1].StatusCode);
                await AssertOneOwner(id, owner.User, isSuspended: true);
                await AssertOffers(id, (candidate.User, Cancelled), (next, Pending));
            }
        }
    }

    [MySqlFact]
    public async Task Permanent_deletion_that_waits_for_a_restoring_deletes_nothing()
    {
        var account = await CreateAccount();
        StopClock();
        await Delete(account);
        MoveClock(TimeSpan.FromDays(30));

        Task job = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {account.User.Id} FOR UPDATE");
            job = Task.Run(RunJob);
            await WaitForBlockedRequest(db);
            await db.Users.Where(u => u.Id == account.User.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.DeactivatedAt, (DateTime?)null).SetProperty(u => u.DeletionDueAt, (DateTime?)null));
            await transaction.CommitAsync();
        });
        await job;

        Assert.Equal(account.User.Username, (await Reload(account.User)).Username);
        Assert.Empty(await GetAudit(account.User, AuditAction.AccountDeleted));
    }

    [MySqlFact]
    public async Task Restoring_that_waits_until_the_time_is_up_is_refused_and_the_account_is_deleted()
    {
        var account = await CreateAccount();
        StopClock();
        await Delete(account);
        MoveClock(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));
        var browser = await LogInToRestore(account);

        Task<HttpResponseMessage> restore = null!;
        Task job = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {account.User.Id} FOR UPDATE");
            restore = Task.Run(() => browser.Post(RestoreUrl));
            await WaitForBlockedRequest(db);
            MoveClock(TimeSpan.FromSeconds(1));
            job = Task.Run(RunJob);
            await WaitForBlockedRequest(db, 2);
            await transaction.CommitAsync();
        });

        await AssertStatus(Unauthorized, restore);
        await job;
        Assert.Equal(0, await Query(db => db.Users.CountAsync(u => u.Id == account.User.Id)));
    }

    [MySqlFact]
    public async Task Several_jobs_at_once_do_everything_once()
    {
        var owner = await CreateAccount();
        var leaving = await CreateAccount();
        var (first, _) = await SignInNew(hasMfa: true);
        var (second, _) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner.User, "Public", (first, Manager), (second, Manager));
        await SetJoined(id, first, DateTime.UtcNow.AddYears(-1));
        var reminded = await CreateAccount();
        var other = await CreateOrganisation(reminded.User, "Public", (second, Manager));
        StopClock();
        await Delete(leaving);
        MoveClock(TimeSpan.FromDays(23));
        await Delete(owner);
        MoveClock(TimeSpan.FromDays(1));
        await Delete(reminded);
        MoveClock(TimeSpan.FromDays(6)); // One offer has ended, one ends tomorrow, and one account is due.

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(RunJob)));

        await AssertOffers(id, (first, Expired), (second, Pending));
        await AssertOffers(other, (second, Pending));
        await AssertAudit(id, AuditAction.OwnershipOfferExpired, "System");
        await AssertAudit(id, AuditAction.OwnershipOffered, "System", 2);
        Assert.Equal(0, await Query(db => db.Users.CountAsync(u => u.Id == leaving.User.Id)));
        Assert.Equal(1, await Query(db => db.AuditLogs.CountAsync(a => a.Action == AuditAction.AccountDeleted && a.EntityId == leaving.User.Id.ToString())));
        await Api.Email.WaitForSubjectAsync(second.Email, "Reminder: an organisation needs a new owner");
        await Api.Email.WaitForSubjectAsync(second.Email, "An organisation needs a new owner", 2);
        await Restore(reminded); // Its email proves that the queue is past everything above.
        await Api.Email.WaitForSubjectAsync(reminded.User.Email, "Your account is restored");
        Assert.Equal((1, 2), (Api.Email.Count(second.Email, "Reminder: an organisation needs a new owner"), Api.Email.Count(second.Email, "An organisation needs a new owner")));
    }
}
