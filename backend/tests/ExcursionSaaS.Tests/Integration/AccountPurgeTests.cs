using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.Json;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>What the maintenance job removes for good.</summary>
public class AccountPurgeTests(ApiFactory api) : AccountDeletionTestBase(api), IClassFixture<ApiFactory>
{
    private const HttpStatusCode Ok = HttpStatusCode.OK, NoContent = HttpStatusCode.NoContent;
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    #region Search for personal data
    /// <summary>Searches every column of every table, so a new one cannot be forgotten.</summary>
    private async Task<List<string>> FindEverywhere(params string[] values)
    {
        var columns = await Query(db => db.Database.SqlQuery<string>($"""
            SELECT CONCAT(c.table_name, '|', c.column_name) AS `Value` FROM information_schema.columns c
            JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
            WHERE c.table_schema = DATABASE() AND c.data_type IN ('char', 'varchar', 'tinytext', 'text', 'mediumtext', 'longtext', 'json')
            """).ToListAsync());
        Assert.True(columns.Count > 30);

        var found = new List<string>();
        await Api.WithDbAsync(async db =>
        {
            foreach (var (table, column) in columns.Select(c => (c.Split('|')[0], c.Split('|')[1])))
                foreach (var value in values)
                {
                    // Names of tables and columns come from the database itself, and cannot be parameters.
                    var sql = $"SELECT COUNT(*) AS `Value` FROM `{table}` WHERE LOWER(CONVERT(`{column}` USING utf8mb4)) LIKE {{0}}";
                    if (await db.Database.SqlQueryRaw<long>(sql, $"%{value.ToLowerInvariant()}%").SingleAsync() > 0)
                        found.Add($"{table}.{column}: {value}");
                }
        });
        return found;
    }

    /// <summary>Every row of any table that still points to the user, except in the audit log, where the ID stays.</summary>
    private async Task<List<string>> FindReferences(int userId)
    {
        var keys = await Query(db => db.Database.SqlQuery<string>($"""
            SELECT CONCAT(table_name, '|', column_name) AS `Value` FROM information_schema.key_column_usage
            WHERE table_schema = DATABASE() AND referenced_table_name = 'User'
            """).ToListAsync());
        Assert.True(keys.Count >= 8);
        var found = new List<string>();
        await Api.WithDbAsync(async db =>
        {
            foreach (var key in keys.Select(k => k.Split('|')))
            {
                var sql = $"SELECT COUNT(*) AS `Value` FROM `{key[0]}` WHERE `{key[1]}` = {{0}}";
                if (await db.Database.SqlQueryRaw<long>(sql, userId).SingleAsync() > 0)
                    found.Add(string.Join('.', key));
            }
        });
        return found;
    }

    private Task<List<string>> AddressesOf(User user) => Query(db => db.AuditLogs
        .Where(a => a.UserId == user.Id && a.IpAddress != null).Select(a => a.IpAddress!).Distinct().ToListAsync());
    #endregion

    #region Permanent deletion
    [MySqlTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_personal_data_is_left_anywhere_and_the_names_are_free_again(bool hasPassword)
    {
        var (other, otherBrowser) = await SignInNew(hasMfa: true);
        var account = await CreateAccount(hasPassword: hasPassword, hasMfa: true);
        var (user, browser) = (account.User, account.Browser);

        // Everything that the account can leave behind.
        var (name, surname) = ($"Xq{NewName()}", $"Zw{NewName()}");
        await AssertStatus(Ok, browser.Send(HttpMethod.Put, "/api/Account", new { name, surname, username = user.Username }));
        var own = await CreateOrganisation(user, "Public", (other, Participant));
        var foreign = await CreateOrganisation(other, "Public", (user, Participant));
        await Api.WithDbAsync(async db =>
        {
            db.Events.Add(new Event { Name = "Own", OrganisationId = own, OwnerId = user.Id });
            db.Events.Add(new Event { Name = "Theirs", OrganisationId = own, OwnerId = other.Id });
            db.Events.Add(new Event { Name = "Foreign", OrganisationId = foreign, OwnerId = user.Id });
            db.Notifications.Add(new Notification { RecipientId = user.Id, OrganisationId = foreign, Message = $"Hello {name}" });
            db.UserPasswordAttempts.Add(new UserPasswordAttempt { UserId = user.Id, FailedAttempts = 1, LastAttemptAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        foreach (var role in new[] { "Guide", "Driver" })
            await AssertStatus(NoContent, otherBrowser.Send(HttpMethod.Put, $"/api/Organisation/{foreign}/members/{user.Id}/role", new { role }));
        await AssertStatus(HttpStatusCode.Unauthorized, Login(new Browser(Api), user, "wrong-password"));
        await AssertStatus(HttpStatusCode.Unauthorized, new Browser(Api).Post("/api/Auth/login", new { username = user.Email, password = "wrong-password" }));
        await AssertStatus(Ok, new Browser(Api).Post("/api/Auth/register", new { name = "Ana", surname = "Anic", username = NewName(), email = user.Email, password = "password1" }));
        await AssertStatus(Ok, new Browser(Api).Post("/api/Auth/forgot-password", new { email = user.Email }));
        StopClock();
        await Delete(account);
        account = await Restore(account);
        await Delete(account);

        var addresses = await AddressesOf(user);
        Assert.NotEmpty(addresses);
        string[] personal = [user.Username, user.Email, name, surname, .. (account.Profile == null ? Array.Empty<string>() : [account.Profile.Subject])];
        var before = await FindEverywhere(personal);
        Assert.Contains(before, f => f.StartsWith("AuditLog.OldValues"));
        Assert.Contains(before, f => f.StartsWith("AuditLog.NewValues"));
        var kept = await Query(db => db.AuditLogs.Where(a => a.UserId == user.Id).OrderBy(a => a.Id).Select(a => new { a.Id, a.Action, a.EntityName, a.EntityId, a.Timestamp }).ToListAsync());
        var othersNames = await Query(db => db.AuditLogs.CountAsync(a => a.UserId == other.Id && a.Username == other.Username));

        MoveClock(TimeSpan.FromDays(30));
        await RunJob();

        Assert.Empty(await FindEverywhere(personal));
        Assert.Empty(await FindReferences(user.Id));
        Assert.Equal(0, await Query(db => db.AuditLogs.CountAsync(a => a.IpAddress != null && addresses.Contains(a.IpAddress))));

        // The action, the time and the IDs stay, and so does everything about other people.
        Assert.Equal(kept, await Query(db => db.AuditLogs.Where(a => a.UserId == user.Id).OrderBy(a => a.Id).Select(a => new { a.Id, a.Action, a.EntityName, a.EntityId, a.Timestamp }).ToListAsync()));
        Assert.Equal(othersNames, await Query(db => db.AuditLogs.CountAsync(a => a.UserId == other.Id && a.Username == other.Username)));
        var entries = await Query(db => db.AuditLogs.Where(a => a.EntityName == "User" && a.EntityId == user.Id.ToString() && a.UserId == null).OrderBy(a => a.Id).ToListAsync());
        Assert.Equal((AuditAction.AccountDeleted, "{\"CausedBy\": \"System\"}", null), (entries[^1].Action, entries[^1].NewValues, entries[^1].OldValues));
        await AssertAudit(own, AuditAction.Delete, "System");

        // The own organisation is gone with everything in it, and the event in the other one belongs to its owner.
        Assert.Null(await OwnerOf(own));
        Assert.Equal(other.Id, (await Query(db => db.Events.SingleAsync(e => e.OrganisationId == own || e.OrganisationId == foreign))).OwnerId);
        await AssertStatus(HttpStatusCode.NotFound, otherBrowser.Get($"/api/Organisation/{own}"));

        // The username and email can be used for a new account.
        await AssertStatus(Ok, new Browser(Api).Post("/api/Auth/register", new { name = "Ana", surname = "Anic", username = user.Username, email = user.Email, password = "password1" }));
        Assert.Equal(user.Username, (await Query(db => db.PendingUserRegistrations.SingleAsync(r => r.Email == user.Email))).Username);
        await Api.Email.WaitForSubjectAsync(user.Email, "Your Voyra verification code");
        if (account.Profile != null)
            await AssertStep("ChooseUsername", await Google(account.Profile));
    }

    [MySqlFact]
    public async Task An_account_is_deleted_after_thirty_days_and_not_a_moment_earlier()
    {
        var account = await CreateAccount();
        var (candidate, browser) = await SignInNew(hasMfa: true);
        var (organiser, _) = await SignInNew();
        var taken = await CreateOrganisation(account.User, "Public", (candidate, Manager));
        var waiting = await CreateOrganisation(account.User, "Public", (organiser, Participant));
        var start = StopClock();
        await Delete(account);
        await AssertStatus(NoContent, Accept(browser, await PendingOffer(taken)));

        MoveClock(TimeSpan.FromDays(30) - Second);
        await RunJob();
        Assert.Equal(start.AddDays(30), (await Reload(account.User)).DeletionDueAt);
        Assert.NotNull(await OwnerOf(waiting));

        MoveClock(Second);
        await RunJob();
        await RunJob();
        Assert.Equal(0, await Query(db => db.Users.CountAsync(u => u.Id == account.User.Id)));
        Assert.Null(await OwnerOf(waiting));
        // What somebody has taken over stays, without the old owner.
        Assert.Equal(candidate.Id, await OwnerOf(taken));
        Assert.Equal(1, await Query(db => db.OrganisationMembers.CountAsync(m => m.OrganisationId == taken)));
        Assert.Equal(1, await Query(db => db.AuditLogs.CountAsync(a => a.Action == AuditAction.AccountDeleted && a.EntityId == account.User.Id.ToString())));
        Assert.Contains("\"PreviousOwnerId\"", (await OrganisationAudit(taken, AuditAction.OwnershipTransferred))[0].NewValues);
    }

    [MySqlFact]
    public async Task A_failure_stops_neither_the_other_accounts_nor_the_next_attempt()
    {
        var (failing, fine) = (await CreateAccount(), await CreateAccount());
        var id = await CreateOrganisation(failing.User);
        var (other, _) = await SignInNew();
        var foreign = await CreateOrganisation(other, "Public", (failing.User, Participant));
        await Api.WithDbAsync(async db => { db.Events.Add(new Event { Name = "Foreign", OrganisationId = foreign, OwnerId = failing.User.Id }); await db.SaveChangesAsync(); });
        StopClock();
        await Delete(failing); // Its turn comes first.
        MoveClock(Second);
        await Delete(fine);
        MoveClock(TimeSpan.FromDays(30));
        // Fails at the last step, after everything else was already deleted in the same transaction.
        // A trigger cannot have parameters.
        var trigger = $"CREATE TRIGGER `fail_one` BEFORE DELETE ON `User` FOR EACH ROW BEGIN IF OLD.`Id` = {failing.User.Id} THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'broken'; END IF; END";
        await Api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(trigger));

        await RunJob();

        Assert.Equal(0, await Query(db => db.Users.CountAsync(u => u.Id == fine.User.Id)));
        Assert.Equal(failing.User.Email, (await Reload(failing.User)).Email);
        Assert.Equal(failing.User.Id, await OwnerOf(id)); // Nothing is half deleted.
        Assert.Equal(failing.User.Id, (await Query(db => db.Events.SingleAsync(e => e.OrganisationId == foreign))).OwnerId);
        Assert.NotEmpty(await Query(db => db.AuditLogs.Where(a => a.UserId == failing.User.Id && a.Username == failing.User.Username).ToListAsync()));

        await Api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER `fail_one`"));
        await RunJob();
        Assert.Equal(0, await Query(db => db.Users.CountAsync(u => u.Id == failing.User.Id)));
        Assert.Null(await OwnerOf(id));
        Assert.Equal(other.Id, (await Query(db => db.Events.SingleAsync(e => e.OrganisationId == foreign))).OwnerId);
    }

    [MySqlFact]
    public async Task Only_logos_that_nobody_else_uses_are_deleted_with_the_account()
    {
        var account = await CreateAccount();
        var (other, _) = await SignInNew();
        Directory.CreateDirectory(Api.LogoFolder);
        string NewFile(string folder, string name)
        {
            File.WriteAllText(Path.Combine(folder, name), "logo");
            return $"/api/uploads/logos/{name}";
        }
        async Task SetLogo(int id, string url) => await Api.WithDbAsync(db =>
            db.Organisations.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.OrganisationLogo, url)));
        var (own, shared) = ($"{Guid.NewGuid():N}.png", $"{Guid.NewGuid():N}.png");
        // The owner chooses the URL, so it can point outside the folder.
        var outside = $"{Guid.NewGuid():N}.png";
        NewFile(Directory.GetParent(Api.LogoFolder)!.FullName, outside);
        await SetLogo(await CreateOrganisation(account.User), NewFile(Api.LogoFolder, own));
        await SetLogo(await CreateOrganisation(account.User), NewFile(Api.LogoFolder, shared));
        await SetLogo(await CreateOrganisation(account.User), $"/api/uploads/logos/../{outside}");
        await SetLogo(await CreateOrganisation(other), $"/api/uploads/logos/{shared}");
        StopClock();
        await Delete(account);

        MoveClock(TimeSpan.FromDays(30) - Second);
        await RunJob();
        Assert.True(File.Exists(Path.Combine(Api.LogoFolder, own)));

        MoveClock(Second);
        await RunJob();
        Assert.Equal(0, await Query(db => db.Users.CountAsync(u => u.Id == account.User.Id)));
        Assert.False(File.Exists(Path.Combine(Api.LogoFolder, own)));
        Assert.True(File.Exists(Path.Combine(Api.LogoFolder, shared)));
        Assert.True(File.Exists(Path.Combine(Api.LogoFolder, "..", outside)));
    }
    #endregion

    #region Audit log
    [MySqlFact]
    public async Task Deleting_a_user_through_the_context_writes_no_personal_data()
    {
        var user = await CreateWithPassword(u => { u.Name = "Xqname"; u.Surname = "Zwsurname"; });
        await Api.WithDbAsync(async db =>
        {
            db.Users.Remove(await db.Users.SingleAsync(u => u.Id == user.Id));
            await db.SaveChangesAsync();
        });
        var entry = await Query(db => db.AuditLogs.SingleAsync(a => a.EntityName == "User" && a.EntityId == user.Id.ToString() && a.Action == AuditAction.Delete));
        foreach (var value in new[] { user.Username, user.Email, user.Name, user.Surname, user.PasswordHash! })
            Assert.DoesNotContain(value, entry.OldValues + entry.NewValues);
    }

    [MySqlFact]
    public async Task Entries_older_than_twelve_months_are_deleted_and_others_stay()
    {
        var now = StopClock();
        AuditLog Entry(string id, DateTime timestamp) => new() { EntityName = "Test", EntityId = id, Action = AuditAction.Update, Timestamp = timestamp };
        await Api.WithDbAsync(async db =>
        {
            db.AuditLogs.AddRange(Entry("old", now.AddMonths(-12) - Second), Entry("limit", now.AddMonths(-12)), Entry("new", now));
            db.AuditLogs.AddRange(Enumerable.Range(0, 2100).Select(i => Entry("many", now.AddYears(-3).AddMinutes(i)))); // More than one batch.
            await db.SaveChangesAsync();
        });
        Task<List<string>> Left() => Query(db => db.AuditLogs.Where(a => a.EntityName == "Test").OrderBy(a => a.Id).Select(a => a.EntityId).ToListAsync());

        await RunJob();
        Assert.Equal(["limit", "new"], await Left());
        MoveClock(Second);
        await RunJob();
        Assert.Equal(["new"], await Left());
    }

    [MySqlFact]
    public async Task Administrators_see_every_event_and_who_caused_it()
    {
        var owner = await CreateAccount();
        var (candidate, browser) = await SignInNew(hasMfa: true);
        var id = await CreateOrganisation(owner.User, "Public", (candidate, Manager));
        await Delete(owner);
        await AssertStatus(NoContent, Accept(browser, await PendingOffer(id)));
        var (_, admin) = await SignInNew(role: Roles.Admin);

        var entries = JsonDocument.Parse(await AssertStatus(Ok, admin.Get($"/api/AuditLog/entity/Organisation/{id}"))).RootElement;
        AuditAction[] expected = [AuditAction.OrganisationSuspended, AuditAction.OwnershipOffered, AuditAction.OwnershipOfferAccepted, AuditAction.OwnershipTransferred, AuditAction.OrganisationReactivated];
        var caused = entries.EnumerateArray().Where(e => expected.Contains((AuditAction)e.GetProperty("action").GetInt32()))
            .ToDictionary(e => (AuditAction)e.GetProperty("action").GetInt32(), e => e.GetProperty("newValues").GetString()!);
        Assert.Equal(expected.Order(), caused.Keys.Order());
        Assert.All(caused, c => Assert.Contains($"\"CausedBy\": \"{(c.Key == AuditAction.OwnershipOffered ? "System" : "User")}\"", c.Value));
        await AssertStatus(HttpStatusCode.Forbidden, browser.Get($"/api/AuditLog/entity/Organisation/{id}"));
    }
    #endregion
}
