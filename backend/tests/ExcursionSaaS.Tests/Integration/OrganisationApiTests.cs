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
        var (owner, _) = await api.SignInAsync(Roles.Owner);
        var id = await Create(owner, Body(NewName()));
        var visitor = api.CreateApiClient();

        await AssertStatus(HttpStatusCode.OK, visitor.GetAsync("/api/Organisation"));
        await AssertStatus(HttpStatusCode.OK, visitor.GetAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.GetAsync("/api/Organisation/joined"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.GetAsync("/api/Organisation/owned"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.PostAsJsonAsync("/api/Organisation", Body(NewName())));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName())));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.DeleteAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.Unauthorized, visitor.PostAsync($"/api/Organisation/{id}/join", null));
    }

    [MySqlFact]
    public async Task Membership_lifecycle()
    {
        var (owner, ownerUser) = await api.SignInAsync(Roles.Owner);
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
        var (owner, _) = await api.SignInAsync(Roles.Owner);
        var (otherOwner, _) = await api.SignInAsync(Roles.Owner);
        var (admin, _) = await api.SignInAsync(Roles.Admin);
        var (user, _) = await api.SignInAsync(Roles.User);
        var id = await Create(owner, Body(NewName()));

        await AssertStatus(HttpStatusCode.Forbidden, user.PostAsJsonAsync("/api/Organisation", Body(NewName())));
        await AssertStatus(HttpStatusCode.Forbidden, otherOwner.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName())));
        await AssertStatus(HttpStatusCode.Forbidden, otherOwner.DeleteAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.NoContent, owner.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName())));
        await AssertStatus(HttpStatusCode.BadRequest, owner.PutAsJsonAsync($"/api/Organisation/{id}", Body(NewName(), plan: "Paid")));
        await AssertStatus(HttpStatusCode.NoContent, admin.DeleteAsync($"/api/Organisation/{id}"));
        await AssertStatus(HttpStatusCode.NotFound, owner.GetAsync($"/api/Organisation/{id}"));
    }

    [MySqlFact]
    public async Task Private_organisations_stay_private()
    {
        var (owner, _) = await api.SignInAsync(Roles.Owner);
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
    public async Task Ownership_transfer()
    {
        var (owner, _) = await api.SignInAsync(Roles.Owner);
        var (next, nextUser) = await api.SignInAsync(Roles.Owner);
        var id = await Create(owner, Body(NewName()));
        await next.PostAsync($"/api/Organisation/{id}/join", null);

        await AssertStatus(HttpStatusCode.OK, owner.PostAsync($"/api/Organisation/{id}/promote/{nextUser.Id}", null));

        await AssertStatus(HttpStatusCode.Forbidden, owner.DeleteAsync($"/api/Organisation/{id}"));
        Assert.Single((await next.GetFromJsonAsync<JsonElement>("/api/Organisation/owned")).EnumerateArray());
    }

    [MySqlFact]
    public async Task Search_filters_and_pages()
    {
        var (owner, _) = await api.SignInAsync(Roles.Owner);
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
        var (owner, _) = await api.SignInAsync(Roles.Owner);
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
        var (owner, _) = await api.SignInAsync(Roles.Owner);
        var (user, _) = await api.SignInAsync(Roles.User);
        static MultipartFormDataContent File(byte[] content)
        {
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return new MultipartFormDataContent { { file, "file", "../../logo.png" } };
        }
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        await AssertStatus(HttpStatusCode.Forbidden, user.PostAsync("/api/Organisation/logo", File(png)));
        await AssertStatus(HttpStatusCode.BadRequest, owner.PostAsync("/api/Organisation/logo", File("<script>"u8.ToArray())));

        var response = await owner.PostAsync("/api/Organisation/logo", File(png));
        var url = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        Assert.Matches("^/api/uploads/logos/[0-9a-f]{32}\\.png$", url);

        var served = await api.CreateApiClient().GetAsync(url);
        Assert.Equal(png, await served.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", Assert.Single(served.Headers.GetValues("X-Content-Type-Options")));
    }

    [MySqlFact]
    public async Task Changes_are_audited_and_visible_only_to_admins()
    {
        var (owner, ownerUser) = await api.SignInAsync(Roles.Owner);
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
