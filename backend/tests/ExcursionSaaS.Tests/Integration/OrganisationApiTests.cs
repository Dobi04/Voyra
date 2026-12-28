using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ExcursionSaaS.Tests.Integration;

[Collection(ApiCollection.Name)]
public class OrganisationApiTests(ApiFactory api)
{
    private static object Body(string name, string visibility = "Public", string plan = "Free",
        decimal? monthlyPrice = null, double? latitude = null, double? longitude = null, string type = "Hiking") => new
    {
        organisationName = name, organisationDescription = "About", organisationLogo = "", visibility, type,
        subscriptionType = plan, monthlyPrice, latitude, longitude
    };

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static MultipartFormDataContent LogoFile(byte[] content)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return new MultipartFormDataContent { { file, "file", "../../logo.png" } };
    }

    private static string NewName() => $"Org {Guid.NewGuid():N}";

    private static async Task<int> Create(HttpClient owner, object body)
    {
        var response = await owner.PostAsJsonAsync("/api/Organisation", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task AssertStatus(HttpStatusCode expected, Task<HttpResponseMessage> request)
        => Assert.Equal(expected, (await request).StatusCode);

    [MySqlFact]
    public async Task Anonymous_visitors_can_browse_but_not_act()
    {
        var (owner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var id = await Create(owner, Body(NewName()));
        var visitor = api.CreateApiClient();

        await AssertStatus(HttpStatusCode.OK, visitor.GetAsync("/api/Organisation"));
        await AssertStatus(HttpStatusCode.OK, visitor.GetAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.GetAsync("/api/Organisation/joined"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.GetAsync("/api/Organisation/owned"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.PostAsJsonAsync("/api/Organisation", Body(NewName())));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.PostAsync("/api/Organisation/logo", LogoFile(Png)));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.PostAsync($"/api/Organisation/{id}/promote/1", null));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName())));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.DeleteAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.PostAsync($"/api/Organisation/{id}/join", null));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.DeleteAsync($"/api/Organisation/{id}/leave"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.DeleteAsync($"/api/Organisation/{id}/members/1"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.GetAsync($"/api/Organisation/{id}/members"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.GetAsync("/api/Organisation/999999999/members"));
    }

    [MySqlFact]
    public async Task Membership_lifecycle()
    {
        var (owner, ownerUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (member, memberUser) = await api.SignInAsync(Roles.User);
        var id = await Create(owner, Body(NewName(), plan: "Paid", monthlyPrice: 10));

        await AssertStatus(HttpStatusCode.OK, member.PostAsync($"/api/Organisation/{id}/join", null));
        await AssertStatus(HttpStatusCode.Conflict, member.PostAsync($"/api/Organisation/{id}/join", null));

        var joined = Assert.Single((await member.GetFromJsonAsync<JsonElement>("/api/Organisation/joined")).EnumerateArray());
        Assert.Equal("PendingPayment", joined.GetProperty("paymentStatus").GetString());
        Assert.Equal(2, joined.GetProperty("memberCount").GetInt32());

        await AssertStatus(HttpStatusCode.Forbidden, member.DeleteAsync($"/api/Organisation/{id}/members/{ownerUser.Id}"));
        await AssertStatus(HttpStatusCode.Conflict, owner.DeleteAsync($"/api/Organisation/{id}/leave"));
        await AssertStatus(HttpStatusCode.OK, owner.DeleteAsync($"/api/Organisation/{id}/members/{memberUser.Id}"));
        await AssertStatus(HttpStatusCode.NotFound, member.DeleteAsync($"/api/Organisation/{id}/leave"));
    }

    [MySqlFact]
    public async Task Only_the_owner_or_an_admin_can_change_or_delete()
    {
        var (owner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (otherOwner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (admin, _) = await api.SignInAsync(Roles.Admin);
        var (user, _) = await api.SignInAsync(Roles.User);
        var id = await Create(owner, Body(NewName()));

        await Create(otherOwner, Body(NewName()));
        await AssertStatus(HttpStatusCode.Forbidden, user.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName())));
        await AssertStatus(HttpStatusCode.Forbidden, user.DeleteAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.Forbidden, otherOwner.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName())));
        await AssertStatus(HttpStatusCode.Forbidden, otherOwner.DeleteAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.NoContent, owner.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName())));
        await AssertStatus(HttpStatusCode.BadRequest, owner.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName(), plan: "Paid")));
        await AssertStatus(HttpStatusCode.NoContent, admin.DeleteAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.NotFound, owner.GetAsync($"/api/Organisation/{id}"));
    }

    [MySqlTheory]
    [InlineData("stranger")]
    [InlineData("member")]
    [InlineData("other owner")]
    public async Task Management_is_refused_and_changes_nothing(string who)
    {
        var (owner, ownerUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (target, targetUser) = await api.SignInAsync(Roles.User);
        var (requester, requesterUser) = await api.SignInAsync(Roles.User, hasMfa: who == "other owner");
        var name = NewName();
        var id = await Create(owner, Body(name));
        await AssertStatus(HttpStatusCode.OK, target.PostAsync($"/api/Organisation/{id}/join", null));
        if (who == "member") await AssertStatus(HttpStatusCode.OK, requester.PostAsync($"/api/Organisation/{id}/join", null));
        if (who == "other owner") await Create(requester, Body(NewName()));

        await AssertStatus(HttpStatusCode.Forbidden, requester.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName())));
        await AssertStatus(HttpStatusCode.Forbidden, requester.DeleteAsync($"/api/Organisation/{id}/members/{targetUser.Id}"));
        await AssertStatus(HttpStatusCode.Forbidden, requester.PostAsync($"/api/Organisation/{id}/promote/{targetUser.Id}", null));
        await AssertStatus(HttpStatusCode.Forbidden, requester.PostAsync($"/api/Organisation/{id}/promote/{requesterUser.Id}", null));
        await AssertStatus(HttpStatusCode.Forbidden, requester.DeleteAsync($"/api/Organisation/{id}"));
        if (who != "member") await AssertStatus(HttpStatusCode.NotFound, requester.DeleteAsync($"/api/Organisation/{id}/leave"));

        await api.WithDbAsync(async db =>
        {
            var organisation = await db.Organisations.Include(o => o.Members).SingleAsync(o => o.Id == id);
            Assert.Equal((name, ownerUser.Id), (organisation.OrganisationName, organisation.OwnerId));
            Assert.Contains(organisation.Members, m => m.MemberId == targetUser.Id && m.Role == OrganisationMemberRole.Participant);
        });
    }

    [MySqlFact]
    public async Task Members_see_the_member_list_without_personal_data()
    {
        var (owner, ownerUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (member, memberUser) = await api.SignInAsync(Roles.User);
        var id = await Create(owner, Body(NewName()));
        await AssertStatus(HttpStatusCode.OK, member.PostAsync($"/api/Organisation/{id}/join", null));

        foreach (var client in new[] { owner, member })
        {
            var page = await client.GetFromJsonAsync<JsonElement>($"/api/Organisation/{id}/members");
            var items = page.GetProperty("items").EnumerateArray().ToList();

            Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
            Assert.Equal([(ownerUser.Id, ownerUser.Username, "Owner"), (memberUser.Id, memberUser.Username, "Participant")],
                items.Select(m => (m.GetProperty("memberId").GetInt32(), m.GetProperty("username").GetString()!, m.GetProperty("role").GetString()!)));
            // The exact set of fields, so a new one with personal data fails here.
            Assert.All(items, m => Assert.Equal(["joinedAt", "memberId", "role", "username"],
                m.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
            Assert.DoesNotContain("@example.test", page.GetRawText());
            Assert.All(items, m => Assert.EndsWith("Z", m.GetProperty("joinedAt").GetString()));
        }

        var details = await member.GetFromJsonAsync<JsonElement>($"/api/Organisation/{id}");
        Assert.Equal("Participant", details.GetProperty("myRole").GetString());
        Assert.EndsWith("Z", details.GetProperty("createdAt").GetString());
    }

    [MySqlFact]
    public async Task Deleting_removes_what_the_page_warns_about()
    {
        var (owner, ownerUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var id = await Create(owner, Body(NewName()));
        await api.WithDbAsync(async db =>
        {
            db.Events.Add(new Event { Name = "Trip", OwnerId = ownerUser.Id, OrganisationId = id, StartDate = DateTime.UtcNow, EndDate = DateTime.UtcNow });
            db.Notifications.Add(new Notification { RecipientId = ownerUser.Id, OrganisationId = id, Message = "Hello" });
            await db.SaveChangesAsync();
        });

        await AssertStatus(HttpStatusCode.NoContent, owner.DeleteAsync($"/api/Organisation/{id}"));

        await api.WithDbAsync(async db =>
        {
            Assert.False(await db.OrganisationMembers.AnyAsync(m => m.OrganisationId == id));
            Assert.False(await db.Events.AnyAsync(e => e.OrganisationId == id));
            Assert.False(await db.Notifications.AnyAsync(n => n.OrganisationId == id));
        });
    }

    [MySqlFact]
    public async Task Member_list_is_paged_with_the_owner_first_even_after_a_transfer()
    {
        var (owner, ownerUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (first, _) = await api.SignInAsync(Roles.User);
        var (last, lastUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var id = await Create(owner, Body(NewName()));
        await first.PostAsync($"/api/Organisation/{id}/join", null);
        await last.PostAsync($"/api/Organisation/{id}/join", null);
        await AssertStatus(HttpStatusCode.OK, owner.PostAsync($"/api/Organisation/{id}/promote/{lastUser.Id}", null));
        await AcceptOnlyOffer(last);

        var pages = new List<JsonElement>();
        for (var page = 1; page <= 2; page++)
            pages.Add(await last.GetFromJsonAsync<JsonElement>($"/api/Organisation/{id}/members?page={page}&pageSize=2"));

        Assert.All(pages, p => Assert.Equal((3, 2), (p.GetProperty("totalCount").GetInt32(), p.GetProperty("totalPages").GetInt32())));
        var ids = pages.SelectMany(p => p.GetProperty("items").EnumerateArray()).Select(m => m.GetProperty("memberId").GetInt32()).ToList();
        Assert.Equal(3, ids.Distinct().Count());
        Assert.Equal([lastUser.Id, ownerUser.Id], ids.Take(2));
    }

    [MySqlFact]
    public async Task Member_list_is_refused_to_everyone_who_is_not_a_member()
    {
        var (owner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (stranger, _) = await api.SignInAsync(Roles.User);
        var (otherOwner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (admin, _) = await api.SignInAsync(Roles.Admin);
        await Create(otherOwner, Body(NewName()));
        var publicId = await Create(owner, Body(NewName()));
        var privateId = await Create(owner, Body(NewName(), visibility: "Private"));

        foreach (var client in new[] { stranger, otherOwner, admin })
        {
            await AssertStatus(HttpStatusCode.Forbidden, client.GetAsync($"/api/Organisation/{publicId}/members"));

            var hidden = await client.GetAsync($"/api/Organisation/{privateId}/members");
            var missing = await client.GetAsync("/api/Organisation/999999999/members");
            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (hidden.StatusCode, missing.StatusCode));
            Assert.Equal(await missing.Content.ReadAsStringAsync(), await hidden.Content.ReadAsStringAsync());
            await AssertStatus(HttpStatusCode.NotFound, client.GetAsync($"/api/Organisation/{privateId}"));
        }
        await AssertStatus(HttpStatusCode.OK, owner.GetAsync($"/api/Organisation/{privateId}/members"));
    }

    [MySqlFact]
    public async Task Private_organisations_stay_private()
    {
        var (owner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (stranger, _) = await api.SignInAsync(Roles.User);
        var name = NewName();
        var id = await Create(owner, Body(name, visibility: "Private", latitude: 1, longitude: 1));

        await AssertStatus(HttpStatusCode.NotFound, stranger.GetAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.Forbidden, stranger.PostAsync($"/api/Organisation/{id}/join", null));
        await AssertStatus(HttpStatusCode.OK, owner.GetAsync($"/api/Organisation/{id}"));

        foreach (var url in new[] { $"/api/Organisation?search={name}", "/api/Organisation/top?count=50", "/api/Organisation/top?count=50&latitude=1&longitude=1" })
            Assert.DoesNotContain(name, await stranger.GetStringAsync(url));
    }

    [MySqlFact]
    public async Task A_user_creates_up_to_the_limit_and_frees_a_place_by_deleting()
    {
        var (user, account) = await api.SignInAsync(Roles.User, hasMfa: true);
        Assert.Empty((await user.GetFromJsonAsync<JsonElement>("/api/Organisation/owned")).EnumerateArray());

        var first = await Create(user, Body(NewName()));
        await Create(user, Body(NewName()));

        var refused = await user.PostAsJsonAsync("/api/Organisation", Body(NewName()));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.StartsWith("You can own up to 2 organisations.",
            (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(2, (await user.GetFromJsonAsync<JsonElement>("/api/Organisation/owned")).GetArrayLength());

        await AssertStatus(HttpStatusCode.NoContent, user.DeleteAsync($"/api/Organisation/{first}"));
        var created = await Create(user, Body(NewName()));
        await api.WithDbAsync(async db =>
        {
            var organisation = await db.Organisations.Include(o => o.Members).SingleAsync(o => o.Id == created);
            Assert.Equal((account.Id, OrganisationStatus.Active), (organisation.OwnerId, organisation.Status));
            Assert.Equal(OrganisationMemberRole.Owner, Assert.Single(organisation.Members).Role);
        });
    }

    [MySqlFact]
    public async Task Simultaneous_requests_cannot_exceed_the_limit()
    {
        var (user, account) = await api.SignInAsync(Roles.User, hasMfa: true);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => user.PostAsJsonAsync("/api/Organisation", Body(NewName()))));

        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(8, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        await api.WithDbAsync(async db => Assert.Equal(2, await db.Organisations.CountAsync(o => o.OwnerId == account.Id)));
    }

    private static async Task AcceptOnlyOffer(HttpClient candidate)
    {
        var offer = Assert.Single((await candidate.GetFromJsonAsync<JsonElement>("/api/Organisation/offers")).EnumerateArray());
        await AssertStatus(HttpStatusCode.NoContent, candidate.PostAsync($"/api/Organisation/offers/{offer.GetProperty("id").GetInt32()}/accept", null));
    }

    [MySqlFact]
    public async Task Admins_have_no_limit()
    {
        var (admin, _) = await api.SignInAsync(Roles.Admin);
        for (var i = 0; i < 3; i++)
            await Create(admin, Body(NewName()));
    }

    [MySqlFact]
    public async Task Receiving_ownership_may_exceed_the_limit_but_then_creating_is_refused()
    {
        var (owner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (next, nextUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var id = await Create(owner, Body(NewName()));
        await Create(next, Body(NewName()));
        await Create(next, Body(NewName()));
        await next.PostAsync($"/api/Organisation/{id}/join", null);

        await AssertStatus(HttpStatusCode.OK, owner.PostAsync($"/api/Organisation/{id}/promote/{nextUser.Id}", null));
        await AcceptOnlyOffer(next);

        Assert.Equal(3, (await next.GetFromJsonAsync<JsonElement>("/api/Organisation/owned")).GetArrayLength());
        await AssertStatus(HttpStatusCode.Conflict, next.PostAsJsonAsync("/api/Organisation", Body(NewName())));
    }

    [MySqlFact]
    public async Task Ownership_transfer()
    {
        var (owner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (next, nextUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var id = await Create(owner, Body(NewName()));
        await next.PostAsync($"/api/Organisation/{id}/join", null);

        await AssertStatus(HttpStatusCode.Forbidden, next.PostAsync($"/api/Organisation/{id}/promote/{nextUser.Id}", null));
        await AssertStatus(HttpStatusCode.OK, owner.PostAsync($"/api/Organisation/{id}/promote/{nextUser.Id}", null));
        await AcceptOnlyOffer(next);

        await AssertStatus(HttpStatusCode.Forbidden, owner.DeleteAsync($"/api/Organisation/{id}"));
        Assert.Single((await next.GetFromJsonAsync<JsonElement>("/api/Organisation/owned")).EnumerateArray());
    }

    [MySqlFact]
    public async Task Search_filters_and_pages()
    {
        var (owner, _) = await api.SignInAsync(Roles.Admin); // Admins may create more than two.
        var marker = NewName();
        foreach (var suffix in new[] { "a", "b", "c" })
            await Create(owner, Body($"{marker} {suffix}", type: suffix == "c" ? "Museum" : "Hiking"));

        var page = await owner.GetFromJsonAsync<JsonElement>($"/api/Organisation?search={marker}&page=2&pageSize=2");
        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, page.GetProperty("totalPages").GetInt32());
        Assert.Equal($"{marker} c", Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("organisationName").GetString());

        var museums = await owner.GetFromJsonAsync<JsonElement>($"/api/Organisation?search={marker}&type=Museum");
        Assert.Equal(1, museums.GetProperty("totalCount").GetInt32());
    }

    [MySqlFact]
    public async Task Nearest_organisations_come_first_with_a_realistic_distance()
    {
        var (owner, _) = await api.SignInAsync(Roles.User, hasMfa: true);
        var noviSad = NewName();
        var nis = NewName();
        await Create(owner, Body(nis, latitude: 43.3209, longitude: 21.8958));
        await Create(owner, Body(noviSad, latitude: 45.2671, longitude: 19.8335));

        // Seen from Belgrade.
        var result = (await owner.GetFromJsonAsync<JsonElement>("/api/Organisation/top?latitude=44.8125&longitude=20.4612&count=50"))
            .EnumerateArray()
            .ToDictionary(o => o.GetProperty("organisationName").GetString()!, o => o.GetProperty("distanceKm").GetDouble());

        Assert.InRange(result[noviSad], 65, 75);
        Assert.InRange(result[nis], 195, 210);
        Assert.Equal(result.Values.Order(), result.Values);
    }

    [MySqlFact]
    public async Task Logo_upload_accepts_images_only_and_serves_them_safely()
    {
        var (owner, _) = await api.SignInAsync(Roles.User, hasMfa: true);

        await AssertStatus(HttpStatusCode.BadRequest, owner.PostAsync("/api/Organisation/logo", LogoFile("<script>"u8.ToArray())));

        var response = await owner.PostAsync("/api/Organisation/logo", LogoFile(Png));
        var url = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        Assert.Matches("^/api/uploads/logos/[0-9a-f]{32}\\.png$", url);

        var served = await api.CreateApiClient().GetAsync(url);
        Assert.Equal(Png, await served.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", Assert.Single(served.Headers.GetValues("X-Content-Type-Options")));
    }

    [MySqlTheory]
    [InlineData(Roles.User)]
    [InlineData(Roles.Admin)]
    public async Task Logo_uploads_are_limited_per_account_and_failures_count(Roles role)
    {
        var (client, _) = await api.SignInAsync(role);
        for (var i = 0; i < 5; i++)
        {
            await AssertStatus(HttpStatusCode.OK, client.PostAsync("/api/Organisation/logo", LogoFile(Png)));
            await AssertStatus(HttpStatusCode.BadRequest, client.PostAsync("/api/Organisation/logo", LogoFile("<script>"u8.ToArray())));
        }

        // Another IP address does not help: the limit follows the account.
        var elsewhere = api.CreateApiClient();
        elsewhere.DefaultRequestHeaders.Add("Cookie", client.DefaultRequestHeaders.GetValues("Cookie"));
        var refused = await elsewhere.PostAsync("/api/Organisation/logo", LogoFile(Png));
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.StartsWith("You can upload up to 10 logos per hour.",
            (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());

        await AssertStatus(HttpStatusCode.OK, client.GetAsync("/api/Organisation/owned"));
        var (other, _) = await api.SignInAsync(Roles.User);
        await AssertStatus(HttpStatusCode.OK, other.PostAsync("/api/Organisation/logo", LogoFile(Png)));
    }

    [MySqlFact]
    public async Task Logo_uploads_keep_the_limit_per_ip_address_before_authentication()
    {
        var visitor = api.CreateApiClient();
        for (var i = 0; i < 100; i++)
            await AssertStatus(HttpStatusCode.Unauthorized, visitor.PostAsync("/api/Organisation/logo", LogoFile(Png)));

        // 429 instead of 401: the request was refused before authentication.
        await AssertStatus(HttpStatusCode.TooManyRequests, visitor.PostAsync("/api/Organisation/logo", LogoFile(Png)));
    }

    [MySqlFact]
    public async Task Changes_are_audited_and_visible_only_to_admins()
    {
        var (owner, ownerUser) = await api.SignInAsync(Roles.User, hasMfa: true);
        var (admin, _) = await api.SignInAsync(Roles.Admin);
        var id = await Create(owner, Body(NewName()));
        await owner.DeleteAsync($"/api/Organisation/{id}");

        await AssertStatus(HttpStatusCode.Forbidden, owner.GetAsync("/api/AuditLog"));
        await AssertStatus(HttpStatusCode.Forbidden, owner.GetAsync($"/api/AuditLog/entity/Organisation/{id}"));

        var entries = (await admin.GetFromJsonAsync<JsonElement>($"/api/AuditLog/entity/Organisation/{id}")).EnumerateArray().ToList();
        Assert.Equal([2, 0], entries.Select(e => e.GetProperty("action").GetInt32())); // newest first: Delete, Create
        Assert.All(entries, e => Assert.Equal(ownerUser.Username, e.GetProperty("username").GetString()));

        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var filtered = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/AuditLog?entityName=Organisation&userId={ownerUser.Id}&action=Delete&dateFrom={today}&dateTo={today}");
        Assert.Equal(1, filtered.GetProperty("totalCount").GetInt32());

        await api.WithDbAsync(async db =>
        {
            var userEntry = await db.AuditLogs.SingleAsync(a => a.EntityName == "User" && a.EntityId == ownerUser.Id.ToString());
            Assert.Contains("\"***\"", userEntry.NewValues);
            Assert.DoesNotContain("unused", userEntry.NewValues);
        });
    }
}
