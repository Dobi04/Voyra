using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>The weekly email to Managers whose role waits for MFA.</summary>
public class MfaReminderTests(ApiFactory api) : AccountDeletionTestBase(api), IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Week = TimeSpan.FromDays(7), Second = TimeSpan.FromSeconds(1);

    private async Task<DateTime?> LastReminder(User user) => (await Reload(user)).MfaReminderSentAt;

    private int Emails(User user) => Api.Email.Count(user.Email, MfaReminderEmail.Subject);

    /// <summary>The queue sends in order, so after this email everything before it has been sent too.</summary>
    private async Task WaitForQueue()
    {
        var (owner, _) = await SignInNew(hasMfa: true);
        var (last, _) = await SignInNew();
        await CreateOrganisation(owner, "Public", (last, Manager));
        await RunJob();
        await Api.Email.WaitForSubjectAsync(last.Email, MfaReminderEmail.Subject);
    }

    [MySqlFact]
    public async Task A_manager_of_several_organisations_gets_one_email_a_week()
    {
        var (owner, _) = await SignInNew(hasMfa: true);
        var (manager, _) = await SignInNew();
        for (var i = 0; i < 3; i++) await CreateOrganisation(owner, "Public", (manager, Manager));
        var start = StopClock();

        await RunJob(); // A Manager from before the reminders existed gets the first one at once.
        await RunJob();
        Assert.Equal(start, await LastReminder(manager));

        MoveClock(Week - Second);
        await RunJob();
        Assert.Equal(start, await LastReminder(manager));

        MoveClock(Second);
        await RunJob();
        Assert.Equal(start + Week, await LastReminder(manager));

        await WaitForQueue();
        Assert.Equal(2, Emails(manager));
        Assert.Contains($"{ApiFactory.PublicUrl}/account/mfa", await Api.Email.WaitForSubjectAsync(manager.Email, MfaReminderEmail.Subject));
    }

    [MySqlFact]
    public async Task Several_instances_at_once_send_one_email()
    {
        var (owner, _) = await SignInNew(hasMfa: true);
        var managers = new List<User>();
        for (var i = 0; i < 10; i++) managers.Add((await SignInNew()).User);
        await CreateOrganisation(owner, "Public", managers.Select(m => (m, Manager)).ToArray());
        StopClock();

        for (var week = 1; week <= 2; week++)
        {
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(RunJob)));
            await WaitForQueue();
            Assert.All(managers, m => Assert.Equal(week, Emails(m)));
            MoveClock(Week);
        }
    }

    [MySqlFact]
    public async Task Reminders_stop_with_mfa_without_the_role_and_after_deleting_the_account()
    {
        var (owner, _) = await SignInNew(hasMfa: true);
        var (protectedOne, _) = await SignInNew();
        var (demoted, _) = await SignInNew();
        var (removed, _) = await SignInNew();
        var (waiting, _) = await SignInNew();
        var deleted = await CreateAccount();
        var id = await CreateOrganisation(owner, "Public", (protectedOne, Manager), (demoted, Manager), (removed, Manager), (deleted.User, Manager), (waiting, Manager));
        var start = StopClock();
        await RunJob();
        User[] stopped = [protectedOne, demoted, removed, deleted.User];
        foreach (var user in stopped.Append(waiting)) Assert.Equal(start, await LastReminder(user));

        await SetMfa(protectedOne, true);
        await Api.WithDbAsync(db => db.OrganisationMembers.Where(m => m.OrganisationId == id && m.MemberId == demoted.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, OrganisationMemberRole.Guide)));
        await Api.WithDbAsync(db => db.OrganisationMembers.Where(m => m.OrganisationId == id && m.MemberId == removed.Id).ExecuteDeleteAsync());
        await Delete(deleted);
        MoveClock(Week);
        await RunJob();

        Assert.Equal(start + Week, await LastReminder(waiting));
        foreach (var user in stopped) Assert.Equal(start, await LastReminder(user));
        await WaitForQueue();
        Assert.Equal(2, Emails(waiting));
        Assert.All(stopped, user => Assert.Equal(1, Emails(user)));

        // Whoever comes back is still a Manager without MFA.
        await Restore(deleted);
        await RunJob();
        Assert.Equal(start + Week, await LastReminder(deleted.User));
    }

    [MySqlFact]
    public async Task Other_roles_get_no_reminder()
    {
        var roles = Enum.GetValues<OrganisationMemberRole>().Except([OrganisationMemberRole.Owner, Manager]).ToList();
        var (owner, _) = await SignInNew(); // Owners and administrators are blocked instead.
        var (_, admin) = await Api.SignInAsync(Roles.Admin, hasMfa: false);
        var members = new List<(User, OrganisationMemberRole)> { (admin, Participant) };
        foreach (var role in roles) members.Add(((await SignInNew()).User, role));
        await CreateOrganisation(owner, "Public", members.ToArray());

        await RunJob();

        foreach (var user in members.Select(m => m.Item1).Append(owner)) Assert.Null(await LastReminder(user));
    }

    [MySqlFact]
    public async Task The_email_about_the_new_role_counts_as_the_first_reminder()
    {
        var (owner, browser) = await SignInNew(hasMfa: true);
        var (member, _) = await SignInNew();
        var (ready, _) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner, "Public", (member, Participant), (ready, Participant));
        var start = StopClock();
        foreach (var user in new[] { member, ready })
            await AssertStatus(HttpStatusCode.NoContent, browser.Send(HttpMethod.Put, $"/api/Organisation/{id}/members/{user.Id}/role", new { role = "Manager" }));
        await Api.Email.WaitForAsync(member.Email, "needs two-factor authentication");
        Assert.Equal(start, await LastReminder(member));
        Assert.Null(await LastReminder(ready));

        MoveClock(Week - Second);
        await RunJob();
        Assert.Equal(start, await LastReminder(member));
        MoveClock(Second);
        await RunJob();
        Assert.Equal(start + Week, await LastReminder(member));
        await WaitForQueue();
        Assert.Equal((1, 0), (Emails(member), Emails(ready)));
    }

    [MySqlFact]
    public async Task One_run_sends_a_limited_number_and_the_next_one_continues()
    {
        var (owner, _) = await SignInNew(hasMfa: true);
        var users = Enumerable.Range(0, 201).Select(_ => NewName()).Select(name => new User
        {
            Name = "Test", Surname = "User", Username = name, Email = $"{name}@example.test", PasswordHash = "unused", isEmailVerified = true
        }).ToList();
        await Api.WithDbAsync(async db => { db.Users.AddRange(users); await db.SaveChangesAsync(); });
        var id = await CreateOrganisation(owner, "Public", users.Select(u => (u, Manager)).ToArray());
        Task<int> Waiting() => Query(db => db.OrganisationMembers.CountAsync(m => m.OrganisationId == id && m.Role == Manager && m.Member.MfaReminderSentAt == null));

        await RunJob();
        Assert.InRange(await Waiting(), 1, 200);
        await RunJob();
        Assert.Equal(0, await Waiting());
    }
}
