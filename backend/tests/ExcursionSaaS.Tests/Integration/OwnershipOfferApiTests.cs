using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.Json;
using static ExcursionSaaS.Domain.Enums.Organisations.OwnershipOfferStatus;

namespace ExcursionSaaS.Tests.Integration;

public class OwnershipOfferApiTests(ApiFactory api) : AccountDeletionTestBase(api), IClassFixture<ApiFactory>
{
    private const HttpStatusCode Ok = HttpStatusCode.OK, NoContent = HttpStatusCode.NoContent, NotFound = HttpStatusCode.NotFound, Conflict = HttpStatusCode.Conflict;
    private const string OfferSubject = "An organisation needs a new owner", SuspendedSubject = "An organisation is suspended",
        AvailableSubject = "An organisation works again", NoCandidateSubject = "An organisation will be deleted", ReceivedSubject = "You are now the owner of an organisation";
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    #region Steps
    /// <summary>An owner and three Managers, who joined in the order oldest, middle, newest, and a member with another role.</summary>
    private sealed record Team(TestAccount Owner, int Id, (User User, Browser Browser) Oldest, (User User, Browser Browser) Middle,
        (User User, Browser Browser) Newest, (User User, Browser Browser) Organiser);

    private async Task<Team> CreateTeam(bool ownerHasMfa = false)
    {
        var owner = await CreateAccount(hasMfa: ownerHasMfa);
        var (newest, middle, oldest, organiser) = (await SignInNew(hasMfa: true), await SignInNew(hasMfa: true), await SignInNew(hasMfa: true), await SignInNew(hasMfa: true));
        var id = await CreateOrganisation(owner.User, "Public", (organiser.User, OrganisationMemberRole.Organiser), (newest.User, Manager), (middle.User, Manager), (oldest.User, Manager));
        // The other role is the oldest member, and still never gets an offer by itself.
        await SetJoined(id, organiser.User, DateTime.UtcNow.AddYears(-5));
        await SetJoined(id, oldest.User, DateTime.UtcNow.AddYears(-3));
        await SetJoined(id, middle.User, DateTime.UtcNow.AddYears(-2));
        await SetJoined(id, newest.User, DateTime.UtcNow.AddYears(-1));
        return new Team(owner, id, oldest, middle, newest, organiser);
    }

    private async Task<JsonElement> MyOffers(Browser browser) => JsonDocument.Parse(await AssertStatus(Ok, browser.Get(Offers))).RootElement;

    private async Task AssertSuspended(int id, Browser member, bool isSuspended) =>
        Assert.Equal(isSuspended, (await Details(member, id)).GetProperty("isSuspended").GetBoolean());
    #endregion

    #region Order of candidates
    [MySqlFact]
    public async Task The_chosen_member_is_first_then_managers_by_length_of_membership_and_nobody_twice()
    {
        var team = await CreateTeam();
        StopClock();
        // Choosing the newest Manager also proves that the same person does not get a second offer.
        await Delete(team.Owner, Choice(team.Id, team.Newest.User));
        await AssertOffers(team.Id, (team.Newest.User, Pending));
        Assert.True((await OffersOf(team.Id))[0].IsChosenByOwner);
        var mail = await Api.Email.WaitForSubjectAsync(team.Newest.User.Email, OfferSubject);
        Assert.Contains($"{ApiFactory.PublicUrl}/my-organisations", mail);
        Assert.DoesNotContain("$", mail); // No price.
        await AssertAudit(team.Id, AuditAction.OrganisationSuspended, "User");
        await AssertAudit(team.Id, AuditAction.OwnershipOffered, "System");

        await AssertStatus(NoContent, Decline(team.Newest.Browser, await PendingOffer(team.Id)));
        await AssertOffers(team.Id, (team.Newest.User, Declined), (team.Oldest.User, Pending));
        await AssertAudit(team.Id, AuditAction.OwnershipOfferDeclined, "User");
        await AssertStatus(NoContent, Decline(team.Oldest.Browser, await PendingOffer(team.Id)));
        await AssertOffers(team.Id, (team.Newest.User, Declined), (team.Oldest.User, Declined), (team.Middle.User, Pending));
        Assert.Equal(0, Api.Email.Count(team.Organiser.User.Email, NoCandidateSubject));

        await AssertStatus(NoContent, Decline(team.Middle.Browser, await PendingOffer(team.Id)));
        await RunJob();
        Assert.Equal(3, (await OffersOf(team.Id)).Count);
        Assert.Equal(1, Api.Email.Count(team.Oldest.User.Email, OfferSubject));
        foreach (var user in new[] { team.Oldest.User, team.Organiser.User })
            Assert.Contains(Api.Clock.StoppedAt!.Value.AddDays(30).ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
                await Api.Email.WaitForSubjectAsync(user.Email, NoCandidateSubject));
        Assert.Equal(1, Api.Email.Count(team.Organiser.User.Email, NoCandidateSubject)); // The job does not repeat it.
        await AssertSuspended(team.Id, team.Organiser.Browser, true);
    }

    [MySqlFact]
    public async Task Without_a_choice_the_longest_serving_manager_is_first_and_silence_passes_the_offer_on_after_seven_days()
    {
        var team = await CreateTeam();
        Assert.Equal(team.Oldest.User.Username, Assert.Single((await Preview(team.Owner.Browser)).GetProperty("organisations").EnumerateArray()).GetProperty("firstCandidate").GetString());
        var start = StopClock();
        await Delete(team.Owner);
        var offer = Assert.Single((await MyOffers(team.Oldest.Browser)).EnumerateArray());
        Assert.Equal((team.Id, "Tours", start.AddDays(7)), (offer.GetProperty("organisationId").GetInt32(), offer.GetProperty("organisationName").GetString(), offer.GetProperty("expiresAt").GetDateTime()));
        Assert.EndsWith("Z", offer.GetProperty("expiresAt").GetString());

        MoveClock(TimeSpan.FromDays(7) - Second);
        await RunJob();
        await AssertOffers(team.Id, (team.Oldest.User, Pending));
        Assert.Equal(1, (await MyOffers(team.Oldest.Browser)).GetArrayLength());

        MoveClock(Second);
        // The time decides, also before the job has run.
        Assert.Equal(0, (await MyOffers(team.Oldest.Browser)).GetArrayLength());
        await AssertStatus(Conflict, Accept(team.Oldest.Browser, offer.GetProperty("id").GetInt32()));
        await AssertStatus(Conflict, Decline(team.Oldest.Browser, offer.GetProperty("id").GetInt32()));
        await RunJob();
        await AssertOffers(team.Id, (team.Oldest.User, Expired), (team.Middle.User, Pending));
        await AssertAudit(team.Id, AuditAction.OwnershipOfferExpired, "System");
        Assert.Equal(start.AddDays(14), (await OffersOf(team.Id))[1].ExpiresAt);
        await RunJob();
        Assert.Equal(2, (await OffersOf(team.Id)).Count);
    }

    [MySqlFact]
    public async Task The_reminder_goes_out_once_one_day_before_the_end()
    {
        var team = await CreateTeam();
        StopClock();
        await Delete(team.Owner);
        var email = team.Oldest.User.Email;
        int Reminders() => Api.Email.Sent.Count(e => e.To == email && e.Subject.Contains("eminder"));

        MoveClock(TimeSpan.FromDays(6) - Second);
        await RunJob();
        Assert.Null((await OffersOf(team.Id))[0].ReminderSentAt);
        MoveClock(Second);
        await RunJob();
        await RunJob();
        MoveClock(TimeSpan.FromHours(5));
        await RunJob();

        Assert.NotNull((await OffersOf(team.Id))[0].ReminderSentAt);
        // The suspension of another organisation proves that the queue is past everything above.
        await AssertStatus(NoContent, Decline(team.Oldest.Browser, await PendingOffer(team.Id)));
        await Api.Email.WaitForSubjectAsync(team.Middle.User.Email, OfferSubject);
        Assert.Equal(1, Reminders());
    }

    [MySqlFact]
    public async Task No_offer_lasts_longer_than_the_account_and_the_last_days_bring_no_new_one()
    {
        var owner = await CreateAccount();
        var managers = new List<(User User, Browser Browser)>();
        for (var i = 0; i < 6; i++) managers.Add(await SignInNew(hasMfa: true));
        var id = await CreateOrganisation(owner.User, "Public", managers.Select(m => (m.User, Manager)).ToArray());
        for (var i = 0; i < managers.Count; i++) await SetJoined(id, managers[i].User, DateTime.UtcNow.AddDays(i - 100));
        var start = StopClock();
        await Delete(owner);

        for (var week = 1; week <= 3; week++)
        {
            MoveClock(TimeSpan.FromDays(7));
            await RunJob();
        }
        MoveClock(TimeSpan.FromDays(4)); // Day 25.
        await AssertStatus(NoContent, Decline(managers[3].Browser, await PendingOffer(id)));
        var last = (await OffersOf(id))[^1];
        Assert.Equal((managers[4].User.Id, start.AddDays(30)), (last.CandidateId, last.ExpiresAt));

        MoveClock(TimeSpan.FromDays(2) + Second); // Less than three days are left.
        await AssertStatus(NoContent, Decline(managers[4].Browser, last.Id));
        await RunJob();
        Assert.DoesNotContain(await OffersOf(id), o => o.Status == Pending);
        await Api.Email.WaitForSubjectAsync(managers[5].User.Email, NoCandidateSubject);
    }

    [MySqlFact]
    public async Task An_offer_can_still_be_made_with_exactly_three_days_left()
    {
        var team = await CreateTeam();
        var start = StopClock();
        await Delete(team.Owner);
        await Api.WithDbAsync(db => db.OwnershipOffers.Where(o => o.OrganisationId == team.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.ExpiresAt, start.AddDays(30))));
        MoveClock(TimeSpan.FromDays(27));
        await AssertStatus(NoContent, Decline(team.Oldest.Browser, await PendingOffer(team.Id)));
        await AssertOffers(team.Id, (team.Oldest.User, Declined), (team.Middle.User, Pending));
        await AssertStatus(NoContent, Accept(team.Middle.Browser, await PendingOffer(team.Id)));
    }

    [MySqlFact]
    public async Task Several_organisations_go_their_own_ways()
    {
        var owner = await CreateAccount();
        var (manager, managerBrowser) = await SignInNew();
        var (guide, guideBrowser) = await SignInNew(hasMfa: true);
        var chosen = await CreateOrganisation(owner.User, "Public", (guide, OrganisationMemberRole.Guide), (manager, Manager));
        var decided = await CreateOrganisation(owner.User, "Private", (guide, OrganisationMemberRole.Guide), (manager, Manager));
        var hopeless = await CreateOrganisation(owner.User, "Public", (guide, OrganisationMemberRole.Guide));
        var alone = await CreateOrganisation(owner.User);

        await Delete(owner, Choice(chosen, guide), Choice(decided), Choice(hopeless, acceptsDeletion: true), Choice(alone, acceptsDeletion: true));

        await AssertOffers(chosen, (guide, Pending));
        await AssertOffers(decided, (manager, Pending));
        await RunJob();
        Assert.Empty(await OffersOf(hopeless));
        Assert.Empty(await OffersOf(alone));
        // Members learn at once that nobody can take over.
        await Api.Email.WaitForSubjectAsync(guide.Email, SuspendedSubject, 3);

        await AssertStatus(NoContent, Accept(guideBrowser, await PendingOffer(chosen)));
        Assert.Equal((guide.Id, owner.User.Id, owner.User.Id, owner.User.Id), (await OwnerOf(chosen), await OwnerOf(decided), await OwnerOf(hopeless), await OwnerOf(alone)));
        await AssertSuspended(chosen, managerBrowser, false);
        await AssertSuspended(decided, managerBrowser, true);
        await AssertSuspended(hopeless, guideBrowser, true);

        // The rest waits together with the account.
        var restored = await Restore(owner);
        await SetMfa(owner.User, true);
        Assert.Equal(3, JsonDocument.Parse(await AssertStatus(Ok, restored.Browser.Get("/api/Organisation/owned"))).RootElement.GetArrayLength());
        Assert.Equal("Participant", (await Details(restored.Browser, chosen)).GetProperty("myRole").GetString());
        await AssertSuspended(hopeless, guideBrowser, false);
    }
    #endregion

    #region Answers
    [MySqlFact]
    public async Task Accepting_changes_the_owner_like_a_transfer_and_ends_the_suspension()
    {
        var team = await CreateTeam();
        var (candidate, browser) = team.Oldest;
        // The limit of two organisations does not apply here.
        await CreateOrganisation(candidate);
        await CreateOrganisation(candidate);
        await Api.WithDbAsync(db => db.OrganisationMembers.Where(m => m.OrganisationId == team.Id && m.MemberId == candidate.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.PaymentStatus, MemberSubscriptionStatus.PendingPayment)));
        async Task<(OrganisationStatus, OrganisationSubscriptionType, decimal?, List<(int, MemberSubscriptionStatus, DateTime)>)> Terms() => await Query(async db =>
        {
            var o = await db.Organisations.Include(o => o.Members).SingleAsync(o => o.Id == team.Id);
            return (o.Status, o.SubscriptionType, o.MonthlyPrice, o.Members.OrderBy(m => m.Id).Select(m => (m.MemberId, m.PaymentStatus, m.JoinedAt)).ToList());
        });
        var before = await Terms();
        await Delete(team.Owner);
        var offerId = await PendingOffer(team.Id);

        await AssertStatus(NoContent, Accept(browser, offerId));

        Assert.Equal(candidate.Id, await OwnerOf(team.Id));
        Assert.Equal((OrganisationMemberRole.Owner, Participant), (await RoleOf(team.Id, candidate), await RoleOf(team.Id, team.Owner.User)));
        var after = await Terms();
        Assert.Equal((before.Item1, before.Item2, before.Item3), (after.Item1, after.Item2, after.Item3));
        Assert.Equal(before.Item4, after.Item4);
        await AssertSuspended(team.Id, team.Organiser.Browser, false);
        Assert.Equal(candidate.Username, (await Details(team.Organiser.Browser, team.Id)).GetProperty("ownerUsername").GetString());
        await AssertStatus(NoContent, browser.Send(HttpMethod.Put, $"/api/Organisation/{team.Id}", Body()));

        await AssertAudit(team.Id, AuditAction.OwnershipOfferAccepted, "User");
        await AssertAudit(team.Id, AuditAction.OrganisationReactivated, "User");
        Assert.Contains($"\"NewOwnerId\": {candidate.Id}", (await AssertAudit(team.Id, AuditAction.OwnershipTransferred, "User")).NewValues);
        await Api.Email.WaitForSubjectAsync(candidate.Email, ReceivedSubject);
        await Api.Email.WaitForSubjectAsync(team.Organiser.User.Email, AvailableSubject);
        Assert.Equal(0, Api.Email.Count(team.Owner.User.Email, AvailableSubject));

        await AssertStatus(Conflict, Accept(browser, offerId));
        await AssertStatus(Conflict, Decline(browser, offerId));

        // The previous owner comes back as an ordinary member.
        var restored = await Restore(team.Owner);
        Assert.Equal(candidate.Id, await OwnerOf(team.Id));
        Assert.Equal("Participant", (await Details(restored.Browser, team.Id)).GetProperty("myRole").GetString());
        await AssertStatus(HttpStatusCode.Forbidden, restored.Browser.Send(HttpMethod.Put, $"/api/Organisation/{team.Id}", Body()));
    }

    private static object Body(string name = "Renamed") => new
    {
        organisationName = name, organisationDescription = "About", organisationLogo = "", visibility = "Public", type = "Hiking", subscriptionType = "Paid", monthlyPrice = 10
    };

    [MySqlFact]
    public async Task Restoring_the_account_before_an_answer_cancels_the_offer_and_keeps_the_owner()
    {
        var team = await CreateTeam(ownerHasMfa: true);
        await Delete(team.Owner);
        var offerId = await PendingOffer(team.Id);

        var restored = await Restore(team.Owner);

        await AssertOffers(team.Id, (team.Oldest.User, Cancelled));
        await AssertAudit(team.Id, AuditAction.OwnershipOfferCancelled, "User");
        await AssertStatus(Conflict, Accept(team.Oldest.Browser, offerId));
        await AssertStatus(Conflict, Decline(team.Oldest.Browser, offerId));
        Assert.Equal(0, (await MyOffers(team.Oldest.Browser)).GetArrayLength());
        Assert.Equal(team.Owner.User.Id, await OwnerOf(team.Id));
        Assert.Equal(OrganisationMemberRole.Owner, await RoleOf(team.Id, team.Owner.User));
        await AssertStatus(NoContent, restored.Browser.Send(HttpMethod.Put, $"/api/Organisation/{team.Id}", Body()));
        await Api.Email.WaitForSubjectAsync(team.Oldest.User.Email, AvailableSubject);

        // Deleting the account again is a new process, so the same people can be asked again.
        await Delete(restored);
        await AssertOffers(team.Id, (team.Oldest.User, Cancelled), (team.Oldest.User, Pending));
    }

    [MySqlFact]
    public async Task Nobody_else_can_see_or_answer_an_offer()
    {
        var team = await CreateTeam();
        await Delete(team.Owner);
        var offerId = await PendingOffer(team.Id);
        var (_, stranger) = await SignInNew();
        var (_, admin) = await SignInNew(role: Roles.Admin);

        foreach (var browser in new[] { team.Middle.Browser, team.Organiser.Browser, stranger, admin })
        {
            Assert.Equal(0, (await MyOffers(browser)).GetArrayLength());
            var missing = await AssertStatus(NotFound, Accept(browser, 999999999));
            Assert.Equal(missing, await AssertStatus(NotFound, Accept(browser, offerId)));
            Assert.Equal(missing, await AssertStatus(NotFound, Decline(browser, offerId)));
        }
        foreach (var browser in new[] { new Browser(Api), await LogInToRestore(team.Owner) })
        {
            await AssertStatus(HttpStatusCode.Unauthorized, browser.Get(Offers));
            await AssertStatus(HttpStatusCode.Unauthorized, Accept(browser, offerId));
            await AssertStatus(HttpStatusCode.Unauthorized, Decline(browser, offerId));
        }
        // Opening the address from an email changes nothing either.
        await AssertStatus(HttpStatusCode.MethodNotAllowed, team.Oldest.Browser.Get($"{Offers}/{offerId}/accept"));
        await AssertOffers(team.Id, (team.Oldest.User, Pending));
    }
    #endregion

    #region Suspension
    [MySqlFact]
    public async Task A_suspended_organisation_is_read_only_for_everyone_and_hidden_from_others()
    {
        var owner = await CreateAccount();
        var (manager, managerBrowser) = await SignInNew(hasMfa: true);
        var (member, memberBrowser) = await SignInNew();
        var (admin, adminMember) = await SignInNew(role: Roles.Admin);
        var (_, adminBrowser) = await SignInNew(role: Roles.Admin);
        var (_, stranger) = await SignInNew();
        var id = await CreateOrganisation(owner.User, "Public", (manager, Manager), (member, Participant), (admin, Participant));
        var name = NewName();
        await Api.WithDbAsync(db => db.Organisations.Where(o => o.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(o => o.OrganisationName, name).SetProperty(o => o.Latitude, 1.0).SetProperty(o => o.Longitude, 1.0)));
        string[] publicLists = [$"/api/Organisation?search={name}", "/api/Organisation/top?count=100", "/api/Organisation/top?latitude=1&longitude=1&count=100"];
        foreach (var url in publicLists) Assert.Contains(name, await AssertStatus(Ok, stranger.Get(url)));
        var start = StopClock();

        await Delete(owner);

        // Reading: members only.
        foreach (var url in publicLists)
            foreach (var browser in new[] { stranger, adminBrowser, managerBrowser, new Browser(Api) })
                Assert.DoesNotContain(name, await AssertStatus(Ok, browser.Get(url)));
        foreach (var browser in new[] { stranger, adminBrowser })
        {
            await AssertStatus(NotFound, browser.Get($"/api/Organisation/{id}"));
            await AssertStatus(NotFound, browser.Get($"/api/Organisation/{id}/members"));
            await AssertStatus(NotFound, browser.Post($"/api/Organisation/{id}/join"));
        }
        foreach (var browser in new[] { managerBrowser, memberBrowser, adminMember })
        {
            var details = await Details(browser, id);
            Assert.True(details.GetProperty("isSuspended").GetBoolean());
            Assert.Equal(start.AddDays(30), details.GetProperty("suspendedUntil").GetDateTime());
            Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (details.GetProperty("ownerId").ValueKind, details.GetProperty("ownerUsername").ValueKind));
            Assert.DoesNotContain(owner.User.Username, await AssertStatus(Ok, browser.Get($"/api/Organisation/{id}/members")));
            var joined = Assert.Single(JsonDocument.Parse(await AssertStatus(Ok, browser.Get("/api/Organisation/joined"))).RootElement.EnumerateArray());
            Assert.Equal(start.AddDays(30), joined.GetProperty("suspendedUntil").GetDateTime());
        }

        // Changing: nobody.
        async Task Refused(HttpStatusCode expected, Browser browser)
        {
            var url = $"/api/Organisation/{id}";
            await AssertStatus(expected, browser.Send(HttpMethod.Put, url, Body()));
            await AssertStatus(expected, browser.Send(HttpMethod.Delete, $"{url}/members/{member.Id}", null));
        }
        await Refused(Conflict, managerBrowser);
        await Refused(Conflict, adminBrowser);
        await Refused(Conflict, adminMember);
        await Refused(HttpStatusCode.Forbidden, memberBrowser);
        foreach (var browser in new[] { adminBrowser, adminMember })
        {
            await AssertStatus(Conflict, browser.Post($"/api/Organisation/{id}/promote/{member.Id}"));
            await AssertStatus(Conflict, browser.Send(HttpMethod.Delete, $"/api/Organisation/{id}", null));
        }
        await AssertStatus(Conflict, memberBrowser.Post($"/api/Organisation/{id}/join"));
        foreach (var browser in new[] { managerBrowser, adminMember })
            await AssertStatus(HttpStatusCode.Forbidden, browser.Send(HttpMethod.Put, $"/api/Organisation/{id}/members/{member.Id}/role", new { role = "Guide" }));

        Assert.Equal((name, owner.User.Id, 4), await Query(async db =>
        {
            var o = await db.Organisations.Include(o => o.Members).SingleAsync(o => o.Id == id);
            return (o.OrganisationName, o.OwnerId, o.Members.Count);
        }));
        foreach (var user in new[] { manager, member, admin })
            await Api.Email.WaitForSubjectAsync(user.Email, SuspendedSubject);

        // Leaving is allowed, and everything works again after the owner returns.
        await AssertStatus(Ok, memberBrowser.Send(HttpMethod.Delete, $"/api/Organisation/{id}/leave", null));
        await Restore(owner);
        foreach (var url in publicLists) Assert.Contains(name, await AssertStatus(Ok, stranger.Get(url)));
        await AssertStatus(NoContent, managerBrowser.Send(HttpMethod.Put, $"/api/Organisation/{id}", Body()));
        await AssertStatus(Ok, stranger.Post($"/api/Organisation/{id}/join"));
    }

    [MySqlFact]
    public async Task Someone_who_joins_while_the_owner_deletes_the_account_does_not_get_into_a_suspended_organisation()
    {
        var (owner, _) = await SignInNew(hasMfa: true);
        var (user, browser) = await SignInNew();
        var id = await CreateOrganisation(owner);
        Task<HttpResponseMessage> join = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `Organisation` WHERE `Id` = {id} FOR UPDATE");
            join = Task.Run(() => browser.Post($"/api/Organisation/{id}/join"));
            await WaitForBlockedRequest(db);
            await db.Users.Where(u => u.Id == owner.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.DeactivatedAt, DateTime.UtcNow).SetProperty(u => u.DeletionDueAt, DateTime.UtcNow.AddDays(30)));
            await transaction.CommitAsync();
        });
        await AssertStatus(NotFound, join);
        Assert.Equal(0, await Query(db => db.OrganisationMembers.CountAsync(m => m.OrganisationId == id && m.MemberId == user.Id)));
    }
    #endregion

    #region Candidates who can no longer take over
    [MySqlFact]
    public async Task A_candidate_who_leaves_loses_the_offer_to_the_next_one()
    {
        var team = await CreateTeam();
        await Delete(team.Owner);
        var offerId = await PendingOffer(team.Id);
        await AssertStatus(Ok, team.Middle.Browser.Send(HttpMethod.Delete, $"/api/Organisation/{team.Id}/leave", null)); // Not a candidate now.
        await AssertOffers(team.Id, (team.Oldest.User, Pending));

        await AssertStatus(Ok, team.Oldest.Browser.Send(HttpMethod.Delete, $"/api/Organisation/{team.Id}/leave", null));

        await AssertOffers(team.Id, (team.Oldest.User, Cancelled), (team.Newest.User, Pending));
        await AssertAudit(team.Id, AuditAction.OwnershipOfferCancelled, "User");
        await AssertStatus(Conflict, Accept(team.Oldest.Browser, offerId));
        await Api.Email.WaitForSubjectAsync(team.Newest.User.Email, OfferSubject);
    }

    [MySqlFact]
    public async Task A_candidate_who_deletes_the_account_loses_the_offer_and_a_manager_who_returns_can_get_one()
    {
        var owner = await CreateAccount();
        var (first, second) = (await CreateAccount(), await CreateAccount(hasMfa: true));
        var id = await CreateOrganisation(owner.User, "Public", (first.User, Manager), (second.User, Manager));
        await SetJoined(id, first.User, DateTime.UtcNow.AddYears(-1));
        await Delete(second);
        await Delete(owner);
        await AssertOffers(id, (first.User, Pending));

        await Delete(first);
        await AssertOffers(id, (first.User, Cancelled));

        // The first one has had an offer. The second one has not.
        await Restore(first);
        await RunJob();
        await AssertOffers(id, (first.User, Cancelled));
        second = await Restore(second);
        await RunJob();
        await AssertOffers(id, (first.User, Cancelled), (second.User, Pending));
        await AssertStatus(NoContent, Accept(second.Browser, await PendingOffer(id)));
    }

    [MySqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Losing_the_role_or_the_membership_ends_the_offer_even_when_the_database_was_changed_directly(bool isRemoved)
    {
        var team = await CreateTeam();
        await Delete(team.Owner);
        await Api.WithDbAsync(db =>
        {
            var membership = db.OrganisationMembers.Where(m => m.OrganisationId == team.Id && m.MemberId == team.Oldest.User.Id);
            return isRemoved ? membership.ExecuteDeleteAsync() : membership.ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, OrganisationMemberRole.Guide));
        });

        await AssertStatus(Conflict, Accept(team.Oldest.Browser, await PendingOffer(team.Id)));
        await RunJob();
        await AssertOffers(team.Id, (team.Oldest.User, Cancelled), (team.Middle.User, Pending));
        await AssertAudit(team.Id, AuditAction.OwnershipOfferCancelled, "System");
    }

    [MySqlFact]
    public async Task A_chosen_member_needs_no_role()
    {
        var team = await CreateTeam();
        await Delete(team.Owner, Choice(team.Id, team.Organiser.User));
        await Api.WithDbAsync(db => db.OrganisationMembers.Where(m => m.OrganisationId == team.Id && m.MemberId == team.Organiser.User.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, Participant)));
        await RunJob();
        await AssertStatus(NoContent, Accept(team.Organiser.Browser, await PendingOffer(team.Id)));
        Assert.Equal(team.Organiser.User.Id, await OwnerOf(team.Id));
    }
    #endregion

    #region Manual transfer
    [MySqlFact]
    public async Task A_manual_transfer_is_immediate_audited_and_tells_the_new_owner()
    {
        var (owner, browser) = await SignInNew(hasMfa: true);
        var (next, _) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner, "Public", (next, Participant));

        await AssertStatus(Ok, browser.Post($"/api/Organisation/{id}/promote/{next.Id}"));

        Assert.Equal(next.Id, await OwnerOf(id));
        await AssertAudit(id, AuditAction.OwnershipTransferred, "User");
        await Api.Email.WaitForSubjectAsync(next.Email, ReceivedSubject);
    }

    [MySqlFact]
    public async Task A_transfer_that_started_before_the_new_owner_deleted_the_account_is_refused()
    {
        var (owner, browser) = await SignInNew(hasMfa: true);
        var (next, _) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner, "Public", (next, Participant));
        Task<HttpResponseMessage> transfer = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {next.Id} FOR UPDATE");
            transfer = Task.Run(() => browser.Post($"/api/Organisation/{id}/promote/{next.Id}"));
            await WaitForBlockedRequest(db);
            await db.Users.Where(u => u.Id == next.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.DeactivatedAt, DateTime.UtcNow).SetProperty(u => u.DeletionDueAt, DateTime.UtcNow.AddDays(30)));
            await transaction.CommitAsync();
        });

        await AssertStatus(HttpStatusCode.Conflict, transfer);
        Assert.Equal(owner.Id, await OwnerOf(id));
    }
    #endregion
}
