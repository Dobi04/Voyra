using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.Json;

namespace ExcursionSaaS.Tests.Integration;

[Collection(ApiCollection.Name)]
public class OrganisationRoleApiTests(ApiFactory api) : GoogleTestBase(api)
{
    private const HttpStatusCode Forbidden = HttpStatusCode.Forbidden;

    #region Steps
    private async Task<(User User, Browser Browser)> SignInNew(bool hasMfa = false, Roles role = Roles.User)
    {
        var (client, user) = await Api.SignInAsync(role);
        if (hasMfa) await SetMfa(user, true);
        var browser = new Browser(Api);
        browser.Cookies["authToken"] = client.DefaultRequestHeaders.GetValues("Cookie").Single()["authToken=".Length..];
        return (user, browser);
    }

    private Task SetMfa(User user, bool isOn) => Api.WithDbAsync(db =>
        db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaEnabledAt, isOn ? DateTime.UtcNow : null)));

    private async Task<int> CreateOrganisation(User owner, string visibility = "Public", params (User User, OrganisationMemberRole Role)[] members)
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

    private static object Body(string name = "Renamed", string visibility = "Public", string plan = "Paid", decimal? monthlyPrice = 10) => new
    {
        organisationName = name, organisationDescription = "About", organisationLogo = "", visibility, type = "Hiking", subscriptionType = plan, monthlyPrice
    };

    private static Task<HttpResponseMessage> Edit(Browser browser, int id, object? body = null) => browser.Send(HttpMethod.Put, $"/api/Organisation/{id}", body ?? Body());
    private static Task<HttpResponseMessage> Remove(Browser browser, int id, User member) => browser.Send(HttpMethod.Delete, $"/api/Organisation/{id}/members/{member.Id}", null);
    private static Task<HttpResponseMessage> Transfer(Browser browser, int id, User member) => browser.Post($"/api/Organisation/{id}/promote/{member.Id}");
    private static Task<HttpResponseMessage> Delete(Browser browser, int id) => browser.Send(HttpMethod.Delete, $"/api/Organisation/{id}", null);
    private static Task<HttpResponseMessage> GetRoles(Browser browser, int id) => browser.Get($"/api/Organisation/{id}/assignable-roles");
    private static Task<HttpResponseMessage> SetRole(Browser browser, int id, User member, object? role) =>
        browser.Send(HttpMethod.Put, $"/api/Organisation/{id}/members/{member.Id}/role", new { role });

    private Task<OrganisationMemberRole> RoleOf(int id, User user) =>
        Query(db => db.OrganisationMembers.Where(m => m.OrganisationId == id && m.MemberId == user.Id).Select(m => m.Role).SingleAsync());

    private Task<List<AuditLog>> RoleAudit(int id) => Query(db => db.AuditLogs
        .Where(a => a.EntityName == "Organisation" && a.EntityId == id.ToString() && a.Action == AuditAction.OrganisationRoleChanged).ToListAsync());
    #endregion

    #region Who may do what
    [MySqlTheory]
    [InlineData("signed out")]
    [InlineData("stranger")]
    [InlineData("Participant")]
    [InlineData("Driver")]
    [InlineData("Guide")]
    [InlineData("Organiser")]
    [InlineData("Manager")] // Without MFA.
    [InlineData("manager of another organisation")]
    [InlineData("owner of another organisation")]
    public async Task Management_is_refused_and_changes_nothing(string who)
    {
        var (owner, _) = await SignInNew();
        var (target, _) = await SignInNew();
        // MFA is on for all of them, so only the role can be the reason, except for the manager.
        var (user, browser) = await SignInNew(hasMfa: who != "Manager");
        var isMember = Enum.TryParse<OrganisationMemberRole>(who, out var role);
        var id = await CreateOrganisation(owner, "Public", isMember ? [(target, OrganisationMemberRole.Participant), (user, role)] : [(target, OrganisationMemberRole.Participant)]);
        if (who == "manager of another organisation") await CreateOrganisation(owner, "Public", (user, OrganisationMemberRole.Manager));
        if (who == "owner of another organisation") await CreateOrganisation(user);
        if (who == "signed out") browser = new Browser(Api);
        var refused = who == "signed out" ? HttpStatusCode.Unauthorized : Forbidden;

        await AssertStatus(refused, Edit(browser, id));
        await AssertStatus(refused, Remove(browser, id, target));
        await AssertStatus(refused, GetRoles(browser, id));
        await AssertStatus(refused, SetRole(browser, id, target, "Guide"));
        await AssertStatus(refused, SetRole(browser, id, user, "Guide"));
        await AssertStatus(refused, Transfer(browser, id, target));
        await AssertStatus(refused, Delete(browser, id));

        var organisation = await Query(db => db.Organisations.Include(o => o.Members).SingleAsync(o => o.Id == id));
        Assert.Equal(("Tours", owner.Id), (organisation.OrganisationName, organisation.OwnerId));
        Assert.Equal(OrganisationMemberRole.Participant, organisation.Members.Single(m => m.MemberId == target.Id).Role);
        if (isMember) Assert.Equal(role, organisation.Members.Single(m => m.MemberId == user.Id).Role);
        Assert.Empty(await RoleAudit(id));
    }

    [MySqlFact]
    public async Task An_admin_who_is_not_the_owner_keeps_the_old_rights_but_assigns_no_roles()
    {
        var (owner, _) = await SignInNew();
        var (target, _) = await SignInNew();
        var (manager, _) = await SignInNew(hasMfa: true);
        var (admin, browser) = await SignInNew(role: Roles.Admin);
        var id = await CreateOrganisation(owner, "Public", (target, OrganisationMemberRole.Participant), (manager, OrganisationMemberRole.Manager), (admin, OrganisationMemberRole.Participant));

        await AssertStatus(Forbidden, GetRoles(browser, id));
        await AssertStatus(Forbidden, SetRole(browser, id, target, "Guide"));
        await AssertStatus(HttpStatusCode.NoContent, Edit(browser, id, Body(visibility: "Private", monthlyPrice: 20)));
        await AssertStatus(HttpStatusCode.OK, Remove(browser, id, manager));
        await AssertStatus(HttpStatusCode.OK, Transfer(browser, id, target));
        await AssertStatus(HttpStatusCode.NoContent, Delete(browser, id));

        // As an owner, an admin assigns roles like every other owner.
        var own = await CreateOrganisation(admin, "Public", (target, OrganisationMemberRole.Participant));
        await AssertStatus(HttpStatusCode.NoContent, SetRole(browser, own, target, "Guide"));
    }

    [MySqlFact]
    public async Task A_manager_with_mfa_edits_details_and_removes_members_but_nothing_more()
    {
        var (owner, _) = await SignInNew();
        var (member, _) = await SignInNew();
        var (other, _) = await SignInNew(hasMfa: true);
        var (manager, browser) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner, "Private", (member, OrganisationMemberRole.Guide), (other, OrganisationMemberRole.Manager), (manager, OrganisationMemberRole.Manager));

        await AssertStatus(HttpStatusCode.NoContent, Edit(browser, id, Body(visibility: "Private")));
        await AssertStatus(Forbidden, Edit(browser, id, Body("Other", visibility: "Public")));
        await AssertStatus(Forbidden, Edit(browser, id, Body("Other", visibility: "Private", monthlyPrice: 1)));
        await AssertStatus(Forbidden, Edit(browser, id, Body("Other", visibility: "Private", plan: "Free", monthlyPrice: null)));
        await AssertStatus(Forbidden, Remove(browser, id, other));
        await AssertStatus(HttpStatusCode.Conflict, Remove(browser, id, owner));
        await AssertStatus(Forbidden, SetRole(browser, id, member, "Driver"));
        await AssertStatus(Forbidden, SetRole(browser, id, manager, "Participant"));
        await AssertStatus(Forbidden, Transfer(browser, id, member));
        await AssertStatus(Forbidden, Delete(browser, id));
        await AssertStatus(HttpStatusCode.OK, Remove(browser, id, member));

        var organisation = await Query(db => db.Organisations.Include(o => o.Members).SingleAsync(o => o.Id == id));
        Assert.Equal(("Renamed", OrganisationVisibility.Private, 10m), (organisation.OrganisationName, organisation.Visibility, organisation.MonthlyPrice));
        Assert.Equal(3, organisation.Members.Count);
    }

    [MySqlFact]
    public async Task The_current_role_and_mfa_state_decide_not_the_session()
    {
        var (owner, ownerBrowser) = await SignInNew();
        var (manager, browser) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner, "Public", (manager, OrganisationMemberRole.Manager));
        await AssertStatus(HttpStatusCode.NoContent, Edit(browser, id));

        await SetMfa(manager, false);
        Assert.Contains("two-factor", await AssertStatus(Forbidden, Edit(browser, id)));
        await SetMfa(manager, true);
        await AssertStatus(HttpStatusCode.NoContent, Edit(browser, id));

        await AssertStatus(HttpStatusCode.NoContent, SetRole(ownerBrowser, id, manager, "Participant"));
        await AssertStatus(Forbidden, Edit(browser, id));
    }

    [MySqlFact]
    public async Task A_manager_cannot_change_an_inactive_organisation()
    {
        var (owner, _) = await SignInNew();
        var (member, _) = await SignInNew();
        var (manager, browser) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner, "Public", (manager, OrganisationMemberRole.Manager), (member, OrganisationMemberRole.Participant));
        await Api.WithDbAsync(db => db.Organisations.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OrganisationStatus.Canceled)));

        await AssertStatus(HttpStatusCode.Conflict, Edit(browser, id));
        await AssertStatus(HttpStatusCode.Conflict, Remove(browser, id, member));
    }
    #endregion

    #region Assigning
    [MySqlFact]
    public async Task The_owner_assigns_every_role_and_the_member_is_told_once()
    {
        var (owner, browser) = await SignInNew();
        var (member, memberBrowser) = await SignInNew();
        var id = await CreateOrganisation(owner, "Private", (member, OrganisationMemberRole.Participant));

        var offered = JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, GetRoles(browser, id))).RootElement.EnumerateArray().Select(r => r.GetProperty("role").GetString()!).ToList();
        Assert.Equal(Enum.GetNames<OrganisationMemberRole>().Except(["Owner"]).Order(), offered.Order());

        foreach (var role in offered) // Participant is the last one.
        {
            await AssertStatus(HttpStatusCode.NoContent, SetRole(browser, id, member, role));
            Assert.Equal(role, (await RoleOf(id, member)).ToString());
            await Api.Email.WaitForAsync(member.Email, $"is now {role}.");
            Assert.Contains($"\"myRole\":\"{role}\"", await AssertStatus(HttpStatusCode.OK, memberBrowser.Get($"/api/Organisation/{id}")));
        }

        var audit = await RoleAudit(id);
        Assert.Equal(offered.Count, audit.Count);
        Assert.All(audit, a => Assert.Equal(owner.Username, a.Username));
        Assert.Contains("Participant", audit[0].OldValues);
        Assert.Contains("Manager", audit[0].NewValues);
        Assert.Contains(member.Username, audit[0].NewValues);
        Assert.DoesNotContain("@example.test", audit[0].NewValues);

        // The same role again changes nothing, so there is no email and no entry.
        Api.Email.LastBody.TryRemove(member.Email, out _);
        await AssertStatus(HttpStatusCode.NoContent, SetRole(browser, id, member, "Participant"));
        // This email proves that the queue is past the unchanged role, which would have been sent before it.
        await AssertStatus(HttpStatusCode.NoContent, SetRole(browser, id, member, "Guide"));
        await Api.Email.WaitForAsync(member.Email, "is now Guide.");
        Assert.Equal(offered.Count + 1, (await RoleAudit(id)).Count);
    }

    [MySqlFact]
    public async Task Invalid_requests_are_refused()
    {
        var (owner, browser) = await SignInNew();
        var (member, _) = await SignInNew();
        var (stranger, strangerBrowser) = await SignInNew();
        var (_, adminBrowser) = await SignInNew(role: Roles.Admin);
        var id = await CreateOrganisation(owner, "Private", (member, OrganisationMemberRole.Participant));

        foreach (var role in new object?[] { "Owner", "owner", "Boss", "3", 3, "", null, "Guide, Driver" })
            await AssertStatus(HttpStatusCode.BadRequest, SetRole(browser, id, member, role));
        await AssertStatus(HttpStatusCode.Conflict, SetRole(browser, id, owner, "Manager"));
        await AssertStatus(HttpStatusCode.Conflict, SetRole(browser, id, stranger, "Manager"));

        // A hidden organisation answers like one that does not exist.
        foreach (var outsider in new[] { strangerBrowser, adminBrowser })
        {
            var missing = await AssertStatus(HttpStatusCode.NotFound, SetRole(outsider, 999999999, member, "Guide"));
            Assert.Equal(missing, await AssertStatus(HttpStatusCode.NotFound, SetRole(outsider, id, member, "Guide")));
            await AssertStatus(HttpStatusCode.NotFound, GetRoles(outsider, id));
        }
        Assert.Equal(OrganisationMemberRole.Participant, await RoleOf(id, member));
        Assert.Empty(await RoleAudit(id));
    }

    [MySqlFact]
    public async Task Role_changes_are_limited_per_owner()
    {
        var (owner, browser) = await SignInNew();
        var (member, _) = await SignInNew();
        var id = await CreateOrganisation(owner, "Public", (member, OrganisationMemberRole.Participant));

        for (var i = 0; i < 30; i++)
            await AssertStatus(HttpStatusCode.NoContent, SetRole(browser, id, member, "Participant"));
        Assert.Contains("30 roles per hour", await AssertStatus(HttpStatusCode.TooManyRequests, SetRole(browser, id, member, "Guide")));
        Assert.Equal(OrganisationMemberRole.Participant, await RoleOf(id, member));

        var (other, otherBrowser) = await SignInNew();
        var otherId = await CreateOrganisation(other, "Public", (member, OrganisationMemberRole.Participant));
        await AssertStatus(HttpStatusCode.NoContent, SetRole(otherBrowser, otherId, member, "Guide"));
    }

    [MySqlFact]
    public async Task A_new_owner_keeps_the_role_when_a_role_change_arrives_during_the_transfer()
    {
        var (owner, browser) = await SignInNew();
        var (next, _) = await SignInNew();
        var id = await CreateOrganisation(owner, "Public", (next, OrganisationMemberRole.Participant));

        // The transfer has started and holds the lock, as a request in another process would.
        Task<HttpResponseMessage> roleChange = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `Organisation` WHERE `Id` = {id} FOR UPDATE");
            roleChange = Task.Run(() => SetRole(browser, id, next, "Guide"));
            await Task.Delay(700);
            Assert.False(roleChange.IsCompleted);

            await db.Organisations.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.OwnerId, next.Id));
            await db.OrganisationMembers.Where(m => m.OrganisationId == id && m.MemberId == next.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, OrganisationMemberRole.Owner));
            await db.OrganisationMembers.Where(m => m.OrganisationId == id && m.MemberId == owner.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, OrganisationMemberRole.Participant));
            await transaction.CommitAsync();
        });

        await AssertStatus(Forbidden, roleChange);
        Assert.Equal(OrganisationMemberRole.Owner, await RoleOf(id, next));
    }

    [MySqlFact]
    public async Task Simultaneous_transfers_and_role_changes_always_leave_exactly_one_owner()
    {
        var (owner, browser) = await SignInNew();
        for (var round = 0; round < 8; round++)
        {
            var (next, _) = await SignInNew();
            var (other, _) = await SignInNew();
            var id = await CreateOrganisation(owner, "Public", (next, OrganisationMemberRole.Participant), (other, OrganisationMemberRole.Participant));

            var responses = await Task.WhenAll(SetRole(browser, id, next, "Driver"), Transfer(browser, id, next), Transfer(browser, id, other), Remove(browser, id, next));

            Assert.All(responses, r => Assert.True((int)r.StatusCode < 500));
            var organisation = await Query(db => db.Organisations.Include(o => o.Members).SingleAsync(o => o.Id == id));
            Assert.Equal(organisation.OwnerId, Assert.Single(organisation.Members, m => m.Role == OrganisationMemberRole.Owner).MemberId);
        }
    }
    #endregion

    #region Two-factor authentication
    [MySqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_manager_must_keep_mfa_but_can_replace_the_app(bool hasPassword)
    {
        var (owner, ownerBrowser) = await SignInNew();
        User user; Browser browser; GoogleProfile? profile = null;
        if (hasPassword) { user = await CreateWithPassword(); browser = await SignIn(user); }
        else (user, browser, profile) = await CreatePasswordless();
        var first = await CreateOrganisation(owner, "Public", (user, OrganisationMemberRole.Participant));
        var second = await CreateOrganisation(owner, "Public", (user, OrganisationMemberRole.Manager));
        await AssertStatus(HttpStatusCode.NoContent, SetRole(ownerBrowser, first, user, "Manager"));
        await Api.Email.WaitForAsync(user.Email, "needs two-factor authentication");
        Assert.Contains("\"isRequired\":true", await AssertStatus(HttpStatusCode.OK, browser.Get(Mfa)));
        await AssertStatus(Forbidden, Edit(browser, first));

        List<string> codes;
        if (hasPassword) (_, codes) = await TurnMfaOn(user, browser);
        else
        {
            await Confirm(browser, profile!, "MfaSetup");
            (_, codes) = await FinishSetup(user, browser, new { code = await RequestCode(browser, user, $"{Mfa}/setup/email-code", "start setting up two-factor") });
        }
        await AssertStatus(HttpStatusCode.NoContent, Edit(browser, first)); // Works at once.

        async Task<object> Proof(string action)
        {
            var code = codes[0];
            codes.RemoveAt(0);
            if (!hasPassword) await Confirm(browser, profile!, action);
            return hasPassword ? new { password = Password, code } : new { code };
        }

        // One organisation is enough to need it.
        await AssertStatus(Forbidden, browser.Post($"{Mfa}/disable", await Proof("MfaDisable")));
        await AssertStatus(HttpStatusCode.NoContent, SetRole(ownerBrowser, first, user, "Participant"));
        await AssertStatus(Forbidden, browser.Post($"{Mfa}/disable", await Proof("MfaDisable")));
        Assert.NotNull((await Reload(user)).MfaEnabledAt);

        var setup = JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/replace", await Proof("MfaReplaceApp")))).RootElement;
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/confirm", new { code = AppCode(setup.GetProperty("manualKey").GetString()!) }));
        var renewed = JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/recovery-codes", await Proof("MfaNewRecoveryCodes")))).RootElement;
        codes = renewed.GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToList();

        await AssertStatus(HttpStatusCode.NoContent, SetRole(ownerBrowser, second, user, "Participant"));
        Assert.Contains("\"isRequired\":false", await AssertStatus(HttpStatusCode.OK, browser.Get(Mfa)));
        await AssertStatus(HttpStatusCode.OK, browser.Post($"{Mfa}/disable", await Proof("MfaDisable")));
        Assert.Null((await Reload(user)).MfaEnabledAt);
    }

    [MySqlFact]
    public async Task Mfa_stays_on_when_the_role_arrives_while_it_is_being_turned_off()
    {
        var (owner, _) = await SignInNew();
        var user = await CreateWithPassword();
        var browser = await SignIn(user);
        var (_, codes) = await TurnMfaOn(user, browser);
        var id = await CreateOrganisation(owner, "Public", (user, OrganisationMemberRole.Participant));

        Task<HttpResponseMessage> disable = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {user.Id} FOR UPDATE");
            disable = Task.Run(() => browser.Post($"{Mfa}/disable", new { password = Password, code = codes[0] }));
            await Task.Delay(1000);
            Assert.False(disable.IsCompleted);
            await db.OrganisationMembers.Where(m => m.OrganisationId == id && m.MemberId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, OrganisationMemberRole.Manager));
            await transaction.CommitAsync();
        });

        await AssertStatus(Forbidden, disable);
        Assert.NotNull((await Reload(user)).MfaEnabledAt);
        Assert.Equal(1, await Query(db => db.UserMfas.CountAsync(m => m.UserId == user.Id)));
        Assert.Empty(await GetAudit(user, AuditAction.MfaDisabled));
    }

    [MySqlFact]
    public async Task Assigning_a_role_waits_until_mfa_is_turned_off_and_then_says_it_is_needed()
    {
        var (owner, browser) = await SignInNew();
        var (member, _) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner, "Public", (member, OrganisationMemberRole.Participant));

        Task<HttpResponseMessage> roleChange = null!;
        await Api.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {member.Id} FOR UPDATE");
            roleChange = Task.Run(() => SetRole(browser, id, member, "Manager"));
            await Task.Delay(700);
            Assert.False(roleChange.IsCompleted);
            await db.Users.Where(u => u.Id == member.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaEnabledAt, (DateTime?)null));
            await transaction.CommitAsync();
        });

        await AssertStatus(HttpStatusCode.NoContent, roleChange);
        await Api.Email.WaitForAsync(member.Email, "needs two-factor authentication");
    }

    [MySqlFact]
    public async Task Only_the_owner_and_the_manager_learn_that_mfa_is_missing()
    {
        var (owner, ownerBrowser) = await SignInNew();
        var (waiting, waitingBrowser) = await SignInNew();
        var (manager, managerBrowser) = await SignInNew(hasMfa: true);
        var (_, memberBrowser) = await SignInNew();
        var (member, participantBrowser) = await SignInNew();
        var (admin, adminBrowser) = await SignInNew(role: Roles.Admin);
        var id = await CreateOrganisation(owner, "Public", (waiting, OrganisationMemberRole.Manager), (manager, OrganisationMemberRole.Manager),
            (member, OrganisationMemberRole.Participant), (admin, OrganisationMemberRole.Participant));

        foreach (var browser in new[] { ownerBrowser, waitingBrowser })
        {
            var items = JsonDocument.Parse(await AssertStatus(HttpStatusCode.OK, browser.Get($"/api/Organisation/{id}/members"))).RootElement.GetProperty("items");
            var marked = Assert.Single(items.EnumerateArray(), m => m.TryGetProperty("isWaitingForMfa", out _));
            Assert.Equal(waiting.Id, marked.GetProperty("memberId").GetInt32());
        }
        foreach (var browser in new[] { managerBrowser, participantBrowser, adminBrowser })
            Assert.DoesNotContain("aitingForMfa", await AssertStatus(HttpStatusCode.OK, browser.Get($"/api/Organisation/{id}/members")));

        // The details only ever describe the person who asks.
        foreach (var (browser, expected) in new[] { (waitingBrowser, "true"), (ownerBrowser, "false"), (managerBrowser, "false"), (participantBrowser, "false"), (memberBrowser, "false") })
            Assert.Contains($"\"isWaitingForMfa\":{expected}", await AssertStatus(HttpStatusCode.OK, browser.Get($"/api/Organisation/{id}")));
    }
    #endregion
}
