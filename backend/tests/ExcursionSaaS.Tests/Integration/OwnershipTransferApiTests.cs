using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.Json;
using static ExcursionSaaS.Domain.Enums.Organisations.OwnershipOfferStatus;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>A manual transfer: the owner offers the organisation, and the member accepts, declines or does not answer.</summary>
public class OwnershipTransferApiTests(ApiFactory api) : AccountDeletionTestBase(api), IClassFixture<ApiFactory>
{
    private const HttpStatusCode Ok = HttpStatusCode.OK, NoContent = HttpStatusCode.NoContent, NotFound = HttpStatusCode.NotFound, Conflict = HttpStatusCode.Conflict;
    private const string OfferSubject = "An organisation is offered to you", ReminderSubject = "Reminder: an organisation is offered to you", AcceptedSubject = "Your organisation has a new owner",
        ReceivedSubject = "You are now the owner of an organisation", DeclinedSubject = "An offer of an organisation was declined",
        ExpiredSubject = "An offer of an organisation has expired", ClosedSubject = "An offer of an organisation is no longer open", SuspendedSubject = "An organisation is suspended";
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    #region Steps
    /// <summary>The next owner is a Guide, and there is a Manager who must never get an offer by themselves.</summary>
    private sealed record Team(TestAccount Owner, TestAccount Next, TestAccount Manager, int Id);

    private async Task<Team> CreateTeam()
    {
        var (owner, next, manager) = (await CreateAccount(hasMfa: true), await CreateAccount(hasMfa: true), await CreateAccount(hasMfa: true));
        return new Team(owner, next, manager, await CreateOrganisation(owner.User, "Public", (next.User, OrganisationMemberRole.Guide), (manager.User, Manager)));
    }

    private static Task<HttpResponseMessage> Offer(Browser browser, int id, User member) => browser.Post($"/api/Organisation/{id}/promote/{member.Id}");
    private static Task<HttpResponseMessage> Withdraw(Browser browser, int offerId) => browser.Post($"{Offers}/{offerId}/withdraw");

    private async Task<int> OfferToNext(Team team)
    {
        await AssertStatus(Ok, Offer(team.Owner.Browser, team.Id, team.Next.User));
        return await PendingOffer(team.Id);
    }

    private async Task AssertOwner(Team team, TestAccount expected)
    {
        Assert.Equal(expected.User.Id, await OwnerOf(team.Id));
        Assert.Equal([expected.User.Id], await Query(db => db.OrganisationMembers
            .Where(m => m.OrganisationId == team.Id && m.Role == OrganisationMemberRole.Owner).Select(m => m.MemberId).ToListAsync()));
    }

    private async Task<JsonElement> PendingTransfer(Browser browser, int id) => (await Details(browser, id)).GetProperty("pendingTransfer");
    private async Task<int> CountOffers(Browser browser) => JsonDocument.Parse(await AssertStatus(Ok, browser.Get(Offers))).RootElement.GetArrayLength();
    #endregion

    #region Answers
    [MySqlFact]
    public async Task Nothing_changes_until_the_offer_is_accepted()
    {
        var team = await CreateTeam();
        var start = StopClock();
        var id = await OfferToNext(team);

        await AssertOwner(team, team.Owner);
        var details = await Details(team.Next.Browser, team.Id);
        Assert.Equal((false, "Guide"), (details.GetProperty("isSuspended").GetBoolean(), details.GetProperty("myRole").GetString()));
        await AssertStatus(HttpStatusCode.Forbidden, Offer(team.Next.Browser, team.Id, team.Manager.User));
        var offer = Assert.Single(JsonDocument.Parse(await AssertStatus(Ok, team.Next.Browser.Get(Offers))).RootElement.EnumerateArray());
        Assert.Equal((id, "Transfer", start.AddDays(7)), (offer.GetProperty("id").GetInt32(), offer.GetProperty("kind").GetString(), offer.GetProperty("expiresAt").GetDateTime()));

        var mail = await Api.Email.WaitForSubjectAsync(team.Next.User.Email, OfferSubject);
        Assert.Contains("subscription", mail);
        Assert.Contains("offer it to another member, who must accept it too", mail);
        Assert.Contains($"{ApiFactory.PublicUrl}/my-organisations", mail);
        Assert.DoesNotContain("two-factor", mail); // They have it.
        Assert.Contains("Transfer", (await AssertAudit(team.Id, AuditAction.OwnershipOffered, "User")).NewValues);

        // Only the owner sees that it is open.
        var pending = await PendingTransfer(team.Owner.Browser, team.Id);
        Assert.Equal((id, team.Next.User.Username, start.AddDays(7)),
            (pending.GetProperty("offerId").GetInt32(), pending.GetProperty("candidateUsername").GetString(), pending.GetProperty("expiresAt").GetDateTime()));
        foreach (var browser in new[] { team.Next.Browser, team.Manager.Browser, new Browser(Api) })
            Assert.Equal(JsonValueKind.Null, (await PendingTransfer(browser, team.Id)).ValueKind);

        await AssertStatus(NoContent, Accept(team.Next.Browser, id));
        await AssertOwner(team, team.Next);
        Assert.Equal(Participant, await RoleOf(team.Id, team.Owner.User));
        await Api.Email.WaitForSubjectAsync(team.Next.User.Email, ReceivedSubject);
        Assert.Contains(team.Next.User.Username, await Api.Email.WaitForSubjectAsync(team.Owner.User.Email, AcceptedSubject));
        await AssertAudit(team.Id, AuditAction.OwnershipOfferAccepted, "User");
        await AssertAudit(team.Id, AuditAction.OwnershipTransferred, "User");
        // It was never suspended.
        Assert.Empty(await OrganisationAudit(team.Id, AuditAction.OrganisationReactivated));
        Assert.Equal(0, Api.Email.Count(team.Manager.User.Email, "An organisation works again"));

        // The new owner passes it on in the same way, also back.
        await AssertStatus(HttpStatusCode.Forbidden, Offer(team.Owner.Browser, team.Id, team.Manager.User));
        await AssertStatus(Ok, Offer(team.Next.Browser, team.Id, team.Owner.User));
        await AssertOwner(team, team.Next);
        await AssertStatus(NoContent, Accept(team.Owner.Browser, await PendingOffer(team.Id)));
        await AssertOwner(team, team.Owner);
    }

    [MySqlFact]
    public async Task After_declining_the_organisation_stays_with_its_owner_and_nobody_else_is_asked()
    {
        var team = await CreateTeam();
        var id = await OfferToNext(team);

        await AssertStatus(NoContent, Decline(team.Next.Browser, id));
        await RunJob();

        await AssertOwner(team, team.Owner);
        await AssertOffers(team.Id, (team.Next.User, Declined));
        Assert.Contains(team.Next.User.Username, await Api.Email.WaitForSubjectAsync(team.Owner.User.Email, DeclinedSubject));
        await Api.Email.WaitForSubjectAsync(team.Next.User.Email, DeclinedSubject);
        Assert.Equal(JsonValueKind.Null, (await PendingTransfer(team.Owner.Browser, team.Id)).ValueKind);
        Assert.False((await Details(team.Manager.Browser, team.Id)).GetProperty("isSuspended").GetBoolean());
        foreach (var answer in new[] { Accept(team.Next.Browser, id), Decline(team.Next.Browser, id), Withdraw(team.Owner.Browser, id) })
            await AssertStatus(Conflict, answer);
        await AssertStatus(Ok, Offer(team.Owner.Browser, team.Id, team.Next.User)); // The same person can be asked again.
    }

    [MySqlFact]
    public async Task Without_an_answer_there_is_one_reminder_and_the_offer_expires_after_seven_days()
    {
        var team = await CreateTeam();
        StopClock();
        var id = await OfferToNext(team);

        MoveClock(TimeSpan.FromDays(6));
        await RunJob();
        await RunJob();
        MoveClock(TimeSpan.FromDays(1) - Second);
        await RunJob();
        await AssertOffers(team.Id, (team.Next.User, Pending));

        // The time decides, also before the job has run.
        MoveClock(Second);
        Assert.Equal(0, await CountOffers(team.Next.Browser));
        Assert.Equal(JsonValueKind.Null, (await PendingTransfer(team.Owner.Browser, team.Id)).ValueKind);
        await AssertStatus(Conflict, Accept(team.Next.Browser, id));
        await AssertStatus(Conflict, Withdraw(team.Owner.Browser, id));

        await RunJob();
        await RunJob();
        await AssertOffers(team.Id, (team.Next.User, Expired));
        await AssertOwner(team, team.Owner);
        await AssertAudit(team.Id, AuditAction.OwnershipOfferExpired, "System");
        foreach (var user in new[] { team.Owner.User, team.Next.User })
        {
            await Api.Email.WaitForSubjectAsync(user.Email, ExpiredSubject);
            Assert.Equal(1, Api.Email.Count(user.Email, ExpiredSubject));
        }
        Assert.Equal(1, Api.Email.Count(team.Next.User.Email, ReminderSubject));
    }

    [MySqlFact]
    public async Task A_new_offer_does_not_wait_until_the_job_closes_an_expired_one()
    {
        var team = await CreateTeam();
        StopClock();
        await OfferToNext(team);
        MoveClock(TimeSpan.FromDays(7));
        await AssertStatus(Ok, Offer(team.Owner.Browser, team.Id, team.Manager.User));
        await AssertOffers(team.Id, (team.Next.User, Expired), (team.Manager.User, Pending));
        await Api.Email.WaitForSubjectAsync(team.Next.User.Email, ExpiredSubject);
    }
    #endregion

    #region Who is refused
    [MySqlFact]
    public async Task Only_the_candidate_answers_and_only_the_owner_withdraws()
    {
        var team = await CreateTeam();
        var other = await CreateTeam();
        var admin = await CreateAccount(Roles.Admin, hasMfa: true);
        var id = await OfferToNext(team);

        foreach (var browser in new[] { team.Owner.Browser, team.Manager.Browser, other.Owner.Browser, admin.Browser })
        {
            await AssertStatus(NotFound, Accept(browser, id));
            await AssertStatus(NotFound, Decline(browser, id));
        }
        foreach (var browser in new[] { team.Next.Browser, team.Manager.Browser, other.Owner.Browser, admin.Browser })
            await AssertStatus(NotFound, Withdraw(browser, id));
        await AssertStatus(HttpStatusCode.Unauthorized, Withdraw(new Browser(Api), id));
        await AssertStatus(HttpStatusCode.Forbidden, Offer(admin.Browser, team.Id, team.Next.User));
        await AssertOffers(team.Id, (team.Next.User, Pending));

        await AssertStatus(NoContent, Withdraw(team.Owner.Browser, id));
        await AssertOffers(team.Id, (team.Next.User, Cancelled));
        await AssertStatus(Conflict, Accept(team.Next.Browser, id));
        await AssertAudit(team.Id, AuditAction.OwnershipOfferCancelled, "User");
        foreach (var user in new[] { team.Owner.User, team.Next.User })
            await Api.Email.WaitForSubjectAsync(user.Email, ClosedSubject);
    }

    [MySqlFact]
    public async Task There_is_one_open_offer_and_at_most_three_in_a_day()
    {
        var team = await CreateTeam();
        StopClock();
        var first = await OfferToNext(team);
        Assert.Contains("Withdraw", await AssertStatus(Conflict, Offer(team.Owner.Browser, team.Id, team.Manager.User)));

        await AssertStatus(NoContent, Withdraw(team.Owner.Browser, first));
        for (var i = 0; i < 2; i++)
            await AssertStatus(NoContent, Withdraw(team.Owner.Browser, await OfferToNext(team)));
        Assert.Contains("3 times in 24 hours", await AssertStatus(Conflict, Offer(team.Owner.Browser, team.Id, team.Manager.User)));

        MoveClock(TimeSpan.FromHours(24) - Second);
        await AssertStatus(Conflict, Offer(team.Owner.Browser, team.Id, team.Manager.User));
        MoveClock(Second);
        await AssertStatus(Ok, Offer(team.Owner.Browser, team.Id, team.Manager.User));
    }

    [MySqlFact]
    public async Task An_offer_that_started_before_the_member_deleted_the_account_is_refused()
    {
        var team = await CreateTeam();
        Task<HttpResponseMessage> offer = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {team.Next.User.Id} FOR UPDATE");
            offer = Task.Run(() => Offer(team.Owner.Browser, team.Id, team.Next.User));
            await WaitForBlockedRequest(db);
            await db.Users.Where(u => u.Id == team.Next.User.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.DeactivatedAt, DateTime.UtcNow).SetProperty(u => u.DeletionDueAt, DateTime.UtcNow.AddDays(30)));
            await transaction.CommitAsync();
        });

        await AssertStatus(Conflict, offer);
        Assert.Empty(await OffersOf(team.Id));
    }
    #endregion

    #region Changes while the offer is open
    [MySqlTheory]
    [InlineData("leaves")]
    [InlineData("is removed")]
    [InlineData("deletes the account")]
    public async Task The_offer_ends_when_the_candidate(string how)
    {
        var team = await CreateTeam();
        await OfferToNext(team);
        if (how == "leaves") await AssertStatus(Ok, team.Next.Browser.Send(HttpMethod.Delete, $"/api/Organisation/{team.Id}/leave", null));
        if (how == "is removed") await AssertStatus(Ok, team.Manager.Browser.Send(HttpMethod.Delete, $"/api/Organisation/{team.Id}/members/{team.Next.User.Id}", null));
        if (how == "deletes the account") await Delete(team.Next);

        await AssertOffers(team.Id, (team.Next.User, Cancelled));
        await AssertOwner(team, team.Owner);
        await Api.Email.WaitForSubjectAsync(team.Owner.User.Email, ClosedSubject);
        Assert.Equal(0, Api.Email.Count(team.Manager.User.Email, OfferSubject));
        if (how == "deletes the account") Assert.Equal(0, Api.Email.Count(team.Next.User.Email, ClosedSubject));
        else await Api.Email.WaitForSubjectAsync(team.Next.User.Email, ClosedSubject);
    }

    [MySqlFact]
    public async Task A_removed_membership_ends_the_offer_even_when_the_database_was_changed_directly()
    {
        var team = await CreateTeam();
        var id = await OfferToNext(team);
        await Api.WithDbAsync(db => db.OrganisationMembers.Where(m => m.OrganisationId == team.Id && m.MemberId == team.Next.User.Id).ExecuteDeleteAsync());
        await AssertStatus(Conflict, Accept(team.Next.Browser, id));
        await RunJob();
        await AssertOffers(team.Id, (team.Next.User, Cancelled));
        await AssertOwner(team, team.Owner);
    }

    [MySqlFact]
    public async Task Another_role_or_another_member_leaving_does_not_end_the_offer()
    {
        var team = await CreateTeam();
        var id = await OfferToNext(team);
        await AssertStatus(NoContent, team.Owner.Browser.Send(HttpMethod.Put, $"/api/Organisation/{team.Id}/members/{team.Next.User.Id}/role", new { role = "Driver" }));
        await AssertStatus(Ok, team.Manager.Browser.Send(HttpMethod.Delete, $"/api/Organisation/{team.Id}/leave", null));
        await RunJob();
        await AssertStatus(NoContent, Accept(team.Next.Browser, id));
        await AssertOwner(team, team.Next);
    }

    [MySqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_the_owner_deletes_the_account_the_rules_of_a_deleted_account_apply(bool isChosenAgain)
    {
        var team = await CreateTeam();
        var id = await OfferToNext(team);
        await Delete(team.Owner, Choice(team.Id, isChosenAgain ? team.Next.User : null));

        var expected = isChosenAgain ? team.Next : team.Manager;
        await AssertOffers(team.Id, (team.Next.User, Cancelled), (expected.User, Pending));
        Assert.Equal([OwnershipOfferKind.Transfer, OwnershipOfferKind.OwnerLeft], (await OffersOf(team.Id)).Select(o => o.Kind));
        await AssertStatus(Conflict, Accept(team.Next.Browser, id));
        await Api.Email.WaitForSubjectAsync(expected.User.Email, "An organisation needs a new owner");
        await Api.Email.WaitForSubjectAsync(team.Manager.User.Email, SuspendedSubject);
        // Someone who gets a new offer at once is not told that the old one has ended.
        if (isChosenAgain) Assert.Equal(0, Api.Email.Count(team.Next.User.Email, ClosedSubject));
        else await Api.Email.WaitForSubjectAsync(team.Next.User.Email, ClosedSubject);

        // The owner who returns does not get the old offer back.
        await Restore(team.Owner);
        Assert.DoesNotContain(await OffersOf(team.Id), o => o.Status == Pending);
        await AssertOwner(team, team.Owner);
    }

    [MySqlFact]
    public async Task Deleting_the_organisation_deletes_the_offer_and_tells_the_candidate()
    {
        var team = await CreateTeam();
        var id = await OfferToNext(team);
        await AssertStatus(NoContent, team.Owner.Browser.Send(HttpMethod.Delete, $"/api/Organisation/{team.Id}", null));
        Assert.Null(await OwnerOf(team.Id));
        Assert.Empty(await OffersOf(team.Id));
        await AssertStatus(NotFound, Accept(team.Next.Browser, id));
        await Api.Email.WaitForSubjectAsync(team.Next.User.Email, ClosedSubject);
        Assert.Equal(0, Api.Email.Count(team.Owner.User.Email, ClosedSubject));
    }
    #endregion

    #region At the same moment
    /// <summary>Both requests wait for the organisation, so they are really simultaneous. Returns both answers.</summary>
    private async Task<HttpStatusCode[]> RunTogether(int id, params Func<Task<HttpResponseMessage>>[] requests)
    {
        var running = new List<Task<HttpResponseMessage>>();
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `Organisation` WHERE `Id` = {id} FOR UPDATE");
            running.AddRange(requests.Select(r => Task.Run(r)));
            await WaitForBlockedRequest(db, requests.Length);
            await transaction.CommitAsync();
        });
        return (await Task.WhenAll(running)).Select(r => r.StatusCode).ToArray();
    }

    [MySqlFact]
    public async Task Accepting_and_withdrawing_at_the_same_moment_have_one_result()
    {
        for (var round = 0; round < 4; round++)
        {
            var team = await CreateTeam();
            var id = await OfferToNext(team);
            var statuses = await RunTogether(team.Id, () => Accept(team.Next.Browser, id), () => Withdraw(team.Owner.Browser, id));

            var isAccepted = statuses[0] == NoContent;
            Assert.Equal(isAccepted ? [NoContent, Conflict] : [Conflict, NoContent], statuses);
            await AssertOffers(team.Id, (team.Next.User, isAccepted ? Accepted : Cancelled));
            await AssertOwner(team, isAccepted ? team.Next : team.Owner);
        }
    }

    [MySqlFact]
    public async Task Accepting_while_the_owner_deletes_the_account_never_loses_the_organisation()
    {
        for (var round = 0; round < 3; round++)
        {
            var team = await CreateTeam();
            var id = await OfferToNext(team);
            var confirmation = await ConfirmDeletion(team.Owner, Choice(team.Id));
            var statuses = await RunTogether(team.Id, () => Accept(team.Next.Browser, id), () => team.Owner.Browser.Post(Deletion, confirmation));

            Assert.Equal(1, statuses.Count(s => (int)s < 300));
            var isAccepted = statuses[0] == NoContent;
            Assert.Equal(Conflict, statuses[isAccepted ? 1 : 0]);
            await AssertOwner(team, isAccepted ? team.Next : team.Owner);
            Assert.Equal(!isAccepted, await Query(db => db.Users.AnyAsync(u => u.Id == team.Owner.User.Id && u.DeactivatedAt != null)));
        }
    }

    [MySqlFact]
    public async Task Two_offers_at_the_same_moment_make_only_one()
    {
        var team = await CreateTeam();
        var statuses = await RunTogether(team.Id, () => Offer(team.Owner.Browser, team.Id, team.Next.User), () => Offer(team.Owner.Browser, team.Id, team.Manager.User));
        Assert.Equal([Ok, Conflict], statuses.Order());
        Assert.Single(await OffersOf(team.Id));
    }
    #endregion
}
