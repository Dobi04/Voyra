using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using NSubstitute;

namespace ExcursionSaaS.Tests.Unit;

public class OrganisationServiceTests
{
    private const int OrganisationId = 1, OwnerId = 10, MemberId = 20, StrangerId = 30, AdminId = 40;

    private readonly IOrganisationRepository _organisations = Substitute.For<IOrganisationRepository>();
    private readonly INotificationRepository _notifications = Substitute.For<INotificationRepository>();
    private readonly OrganisationService _service;

    public OrganisationServiceTests()
    {
        _organisations.ExecuteWithUserLockAsync(Arg.Any<int>(), Arg.Any<Func<Task>>()).Returns(call => call.Arg<Func<Task>>()());
        _service = new OrganisationService(_organisations, _notifications);
    }

    private Organisation AddOrganisation(Action<Organisation>? change = null)
    {
        var organisation = new Organisation
        {
            Id = OrganisationId, OrganisationName = "Tours", OwnerId = OwnerId,
            Owner = new User { Id = OwnerId, Username = "owner" },
            Visibility = OrganisationVisibility.Public,
            Members =
            {
                new OrganisationMember { MemberId = OwnerId, Role = OrganisationMemberRole.Owner },
                new OrganisationMember { MemberId = MemberId, Role = OrganisationMemberRole.Participant }
            }
        };
        change?.Invoke(organisation);
        _organisations.GetOrganisationByIdAsync(OrganisationId).Returns(organisation);
        return organisation;
    }

    private static CreateOrganisationDTO CreateDto(Action<CreateOrganisationDTO>? change = null)
    {
        var dto = new CreateOrganisationDTO { OrganisationName = "Tours", OrganisationDescription = "About", Visibility = "Public" };
        change?.Invoke(dto);
        return dto;
    }

    private static UpdateOrganisationDTO UpdateDto() => new()
    {
        OrganisationName = "Renamed", OrganisationDescription = "About", Visibility = "Private", SubscriptionType = "Free"
    };

    // Every management action shares the same permission rule.
    public static TheoryData<string> ManagementActions => new() { "update", "delete", "remove", "transfer" };

    private Task Run(string action, int requesterId, Roles role) => action switch
    {
        "update" => _service.UpdateOrganisationAsync(OrganisationId, UpdateDto(), requesterId, role),
        "delete" => _service.DeleteOrganisationAsync(OrganisationId, requesterId, role),
        "remove" => _service.RemoveFromOrganisationAsync(OrganisationId, requesterId, role, MemberId),
        "transfer" => _service.TransferOwnershipAsync(OrganisationId, requesterId, role, MemberId),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    [Theory]
    [MemberData(nameof(ManagementActions))]
    public async Task Management_is_denied_to_members_and_other_owners(string action)
    {
        AddOrganisation();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Run(action, MemberId, Roles.User));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Run(action, StrangerId, Roles.User));
        await _organisations.DidNotReceive().SaveChangesAsync();
    }

    [Theory]
    [MemberData(nameof(ManagementActions))]
    public async Task Management_is_allowed_to_the_owner_and_admins(string action)
    {
        AddOrganisation();
        await Run(action, OwnerId, Roles.User);
        AddOrganisation();
        await Run(action, AdminId, Roles.Admin);

        await _organisations.Received(2).SaveChangesAsync();
    }

    [Theory]
    [MemberData(nameof(ManagementActions))]
    public async Task Management_of_a_missing_organisation_is_not_found(string action)
        => await Assert.ThrowsAsync<KeyNotFoundException>(() => Run(action, AdminId, Roles.Admin));

    [Fact]
    public async Task Create_adds_the_creator_as_owner_member()
    {
        Organisation? saved = null;
        await _organisations.AddAsync(Arg.Do<Organisation>(o => { saved = o; o.Owner = new User { Username = "owner" }; }));
        _organisations.GetOrganisationByIdAsync(Arg.Any<int>()).Returns(_ => saved);

        var result = await _service.CreateOrganisationAsync(CreateDto(), OwnerId, Roles.User);

        Assert.True(result.IsMember);
        var member = Assert.Single(saved!.Members);
        Assert.Equal((OwnerId, OrganisationMemberRole.Owner), (member.MemberId, member.Role));
    }

    [Theory]
    [InlineData(OrganisationService.MaxOwnedOrganisations)]
    [InlineData(OrganisationService.MaxOwnedOrganisations + 1)]
    public async Task Create_refuses_a_user_at_or_over_the_limit(int owned)
    {
        _organisations.CountOwnedByUserAsync(OwnerId).Returns(owned);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.CreateOrganisationAsync(CreateDto(), OwnerId, Roles.User));

        Assert.Contains($"up to {OrganisationService.MaxOwnedOrganisations} organisations", error.Message);
        await _organisations.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    public static TheoryData<string, string, double?, double?, string> InvalidPlans => new()
    {
        { "Public", "Paid", null, null, "" },
        { "Public", "Paid", 0, 0, "" },
        { "Public", "Free", 5, null, "" },
        { "Hidden", "Free", null, null, "" },
        { "0", "Free", null, null, "" },
        { "Public", "Gold", null, null, "" },
        { "Public", "Free", null, null, "https://evil.example/logo.png" }
    };

    [Theory]
    [MemberData(nameof(InvalidPlans))]
    public async Task Create_rejects_invalid_values(string visibility, string plan, double? monthly, double? yearly, string logo)
    {
        var dto = CreateDto(d =>
        {
            d.Visibility = visibility;
            d.SubscriptionType = plan;
            d.MonthlyPrice = (decimal?)monthly;
            d.YearlyPrice = (decimal?)yearly;
            d.OrganisationLogo = logo;
        });

        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateOrganisationAsync(dto, OwnerId, Roles.User));
        await _organisations.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    [Fact]
    public async Task Private_organisation_is_hidden_from_strangers_but_visible_to_members()
    {
        AddOrganisation(o => o.Visibility = OrganisationVisibility.Private);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GetOrganisationByIdAsync(OrganisationId, StrangerId));
        Assert.True((await _service.GetOrganisationByIdAsync(OrganisationId, MemberId)).IsMember);
    }

    [Theory]
    [InlineData(OwnerId, "Owner")]
    [InlineData(MemberId, "Participant")]
    [InlineData(StrangerId, null)]
    public async Task Details_say_the_role_of_the_requester(int requesterId, string? expected)
    {
        AddOrganisation();

        var details = await _service.GetOrganisationByIdAsync(OrganisationId, requesterId);

        Assert.Equal((expected, expected != null), (details.MyRole, details.IsMember));
    }

    private void AllowAccess(int userId, bool hasMembership, OrganisationVisibility visibility = OrganisationVisibility.Public,
        OrganisationStatus status = OrganisationStatus.Active)
        => _organisations.GetAccessAsync(OrganisationId, userId).Returns(new OrganisationAccessProjectionDTO
        {
            OwnerId = OwnerId, HasMembership = hasMembership, Visibility = visibility, Status = status
        });

    [Fact]
    public async Task Member_list_is_refused_to_strangers()
    {
        AllowAccess(StrangerId, hasMembership: false);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetMembersAsync(OrganisationId, StrangerId, 1, 10));

        AllowAccess(StrangerId, hasMembership: false, OrganisationVisibility.Private);
        var hidden = await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GetMembersAsync(OrganisationId, StrangerId, 1, 10));
        var missing = await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GetMembersAsync(999, StrangerId, 1, 10));
        Assert.Equal(missing.Message, hidden.Message);

        await _organisations.DidNotReceiveWithAnyArgs().GetMembersAsync(default, default, default);
    }

    [Fact]
    public async Task Member_list_of_an_inactive_organisation_is_only_for_the_owner()
    {
        AllowAccess(MemberId, hasMembership: true, status: OrganisationStatus.Canceled);
        AllowAccess(OwnerId, hasMembership: true, status: OrganisationStatus.Canceled);
        _organisations.GetMembersAsync(OrganisationId, 1, 10).Returns((new List<OrganisationMemberDTO>(), 0));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.GetMembersAsync(OrganisationId, MemberId, 1, 10));
        Assert.Equal(0, (await _service.GetMembersAsync(OrganisationId, OwnerId, 1, 10)).TotalPages);
    }

    [Theory]
    [InlineData(0, 0, 1, 10)]
    [InlineData(-5, 500, 1, 100)]
    [InlineData(3, 7, 3, 7)]
    public async Task Member_list_clamps_paging(int page, int size, int expectedPage, int expectedSize)
    {
        AllowAccess(MemberId, hasMembership: true);
        _organisations.GetMembersAsync(OrganisationId, expectedPage, expectedSize).Returns((new List<OrganisationMemberDTO>(), 101));

        var result = await _service.GetMembersAsync(OrganisationId, MemberId, page, size);

        Assert.Equal((expectedPage, expectedSize, 101), (result.Page, result.PageSize, result.TotalCount));
        Assert.Equal((int)Math.Ceiling(101d / expectedSize), result.TotalPages);
    }

    [Fact]
    public async Task Inactive_organisation_is_visible_only_to_its_owner()
    {
        AddOrganisation(o => o.Status = OrganisationStatus.Canceled);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.GetOrganisationByIdAsync(OrganisationId, MemberId));
        Assert.Equal("Canceled", (await _service.GetOrganisationByIdAsync(OrganisationId, OwnerId)).Status);
    }

    [Theory]
    [InlineData(OrganisationSubscriptionType.Free, MemberSubscriptionStatus.Free)]
    [InlineData(OrganisationSubscriptionType.Paid, MemberSubscriptionStatus.PendingPayment)]
    public async Task Join_sets_payment_status_from_the_plan(OrganisationSubscriptionType plan, MemberSubscriptionStatus expected)
    {
        AddOrganisation(o => o.SubscriptionType = plan);

        await _service.JoinOrganisationAsync(OrganisationId, StrangerId);

        await _organisations.Received(1).AddMemberAsync(Arg.Is<OrganisationMember>(m =>
            m.MemberId == StrangerId && m.PaymentStatus == expected && m.Role == OrganisationMemberRole.Participant));
    }

    [Fact]
    public async Task Join_is_refused_for_members_private_and_inactive_organisations()
    {
        AddOrganisation();
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.JoinOrganisationAsync(OrganisationId, MemberId));

        AddOrganisation(o => o.Visibility = OrganisationVisibility.Private);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.JoinOrganisationAsync(OrganisationId, StrangerId));

        AddOrganisation(o => o.Status = OrganisationStatus.Delayed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.JoinOrganisationAsync(OrganisationId, StrangerId));

        await _organisations.DidNotReceiveWithAnyArgs().AddMemberAsync(default!);
    }

    [Fact]
    public async Task Leave_removes_a_member_but_not_the_owner_or_a_stranger()
    {
        AddOrganisation();

        await _service.LeaveOrganisationAsync(OrganisationId, MemberId);

        _organisations.Received(1).RemoveMember(Arg.Is<OrganisationMember>(m => m.MemberId == MemberId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.LeaveOrganisationAsync(OrganisationId, OwnerId));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.LeaveOrganisationAsync(OrganisationId, StrangerId));
    }

    [Fact]
    public async Task Owner_cannot_be_removed_even_by_an_admin()
    {
        AddOrganisation();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RemoveFromOrganisationAsync(OrganisationId, AdminId, Roles.Admin, OwnerId));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RemoveFromOrganisationAsync(OrganisationId, OwnerId, Roles.User, OwnerId));
    }

    [Fact]
    public async Task Transfer_swaps_owner_and_participant_roles()
    {
        var organisation = AddOrganisation();

        await _service.TransferOwnershipAsync(OrganisationId, OwnerId, Roles.User, MemberId);

        Assert.Equal(MemberId, organisation.OwnerId);
        Assert.Equal(OrganisationMemberRole.Owner, organisation.Members.Single(m => m.MemberId == MemberId).Role);
        Assert.Equal(OrganisationMemberRole.Participant, organisation.Members.Single(m => m.MemberId == OwnerId).Role);
    }

    [Fact]
    public async Task Transfer_requires_a_member_who_is_not_the_owner_yet()
    {
        AddOrganisation();

        foreach (var target in new[] { OwnerId, StrangerId })
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => _service.TransferOwnershipAsync(OrganisationId, OwnerId, Roles.User, target));
    }

    [Theory]
    [InlineData(0, 0, 1, 20)]
    [InlineData(-5, 500, 1, 100)]
    [InlineData(3, 10, 3, 10)]
    public async Task List_clamps_paging(int page, int size, int expectedPage, int expectedSize)
    {
        _organisations.GetPagedAsync(null, null, expectedPage, expectedSize)
            .Returns((new List<OrganisationSummaryProjectionDTO>(), 101));

        var result = await _service.GetOrganisationsAsync(new OrganisationFilterDTO { Page = page, PageSize = size });

        Assert.Equal((expectedPage, expectedSize), (result.Page, result.PageSize));
        Assert.Equal((int)Math.Ceiling(101d / expectedSize), result.TotalPages);
    }

    [Fact]
    public async Task Joined_list_includes_unread_notification_counts()
    {
        _organisations.GetMembershipsByUserAsync(MemberId).Returns(
        [
            new JoinedOrganisationProjectionDTO { OrganisationId = 1 },
            new JoinedOrganisationProjectionDTO { OrganisationId = 2 }
        ]);
        _notifications.GetUnreadNotificationCountsForUserAsync(MemberId).Returns(new Dictionary<int, int> { [2] = 4 });

        var result = await _service.GetJoinedOrganisationsAsync(MemberId);

        Assert.Equal([0, 4], result.Select(o => o.UnreadNotificationsCount));
    }
}
