using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Organisations;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using NSubstitute;

namespace ExcursionSaaS.Tests.Unit;

public class OrganisationServiceTests
{
    private const int OrganisationId = 1, OwnerId = 10, MemberId = 20, StrangerId = 30, AdminId = 40, OtherId = 50;

    private readonly IOrganisationRepository _organisations = Substitute.For<IOrganisationRepository>();
    private readonly INotificationRepository _notifications = Substitute.For<INotificationRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUserMfaRepository _mfa = Substitute.For<IUserMfaRepository>();
    private readonly IAuditLogRepository _audit = Substitute.For<IAuditLogRepository>();
    private readonly IEmailQueue _emails = Substitute.For<IEmailQueue>();
    private readonly IOwnershipRepository _ownership = Substitute.For<IOwnershipRepository>();
    private readonly List<int> _usersWithMfa = [OwnerId, AdminId];
    private readonly OrganisationService _service;

    public OrganisationServiceTests()
    {
        _organisations.ExecuteWithUserLockAsync(Arg.Any<int>(), Arg.Any<Func<Task>>()).Returns(call => call.Arg<Func<Task>>()());
        _organisations.ExecuteWithOrganisationLockAsync(Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<Func<Task>>()).Returns(call => call.Arg<Func<Task>>()());
        _ownership.ExecuteWithLocksAsync(Arg.Any<Func<Task<RowLocks>>>(), Arg.Any<Func<Task<List<QueuedEmail>>>>()).Returns(call => call.Arg<Func<Task<List<QueuedEmail>>>>()());
        _ownership.FindPendingOfferAsync(Arg.Any<int>()).Returns((OwnershipOffer?)null);
        _mfa.FindUsersWithoutMfaAsync(Arg.Any<IReadOnlyCollection<int>>()).Returns(call => call.Arg<IReadOnlyCollection<int>>().Except(_usersWithMfa).ToList());
        _users.FindByIdAsync(Arg.Any<int>()).Returns(call => new User
        {
            Id = call.Arg<int>(), Username = $"user{call.Arg<int>()}", Name = "Ana", Email = $"user{call.Arg<int>()}@example.test",
            MfaEnabledAt = _usersWithMfa.Contains(call.Arg<int>()) ? DateTime.UtcNow : null
        });
        _service = new OrganisationService(_organisations, _notifications, _users, _mfa, _audit, Substitute.For<ICurrentUserService>(), _emails,
            _ownership, Substitute.For<IOwnershipTransferProcess>(), Substitute.For<IAppLinks>(), TimeProvider.System);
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
        _usersWithMfa.Add(MemberId); // The new owner needs it.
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

    #region Roles
    private static OrganisationMemberRole[] AllRoles => Enum.GetValues<OrganisationMemberRole>();
    private static string[] AllActions => ["edit", "edit terms", "remove", "assign", "transfer", "delete"];

    // What each role may do, written out separately from the policy, so changing a right by mistake fails here.
    private static string[] Allowed(string who) => who switch
    {
        "Owner" => AllActions,
        "Admin" => ["edit", "edit terms", "remove", "transfer", "delete"],
        "Manager with MFA" => ["edit", "remove"],
        _ => []
    };

    public static TheoryData<string, string> EveryoneAndEveryAction
    {
        get
        {
            var everyone = AllRoles.Select(r => r.ToString()).Concat(["Manager with MFA", "Admin", "Stranger"]);
            var data = new TheoryData<string, string>();
            foreach (var who in everyone)
                foreach (var action in AllActions)
                    data.Add(who, action);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryoneAndEveryAction))]
    public async Task Every_role_can_do_exactly_what_it_may(string who, string action)
    {
        var requesterId = who switch { "Owner" => OwnerId, "Admin" => AdminId, "Stranger" => StrangerId, _ => OtherId };
        AddOrganisation(o =>
        {
            if (requesterId == OtherId)
                o.Members.Add(new OrganisationMember { MemberId = OtherId, Role = Enum.Parse<OrganisationMemberRole>(who.Split(' ')[0]) });
        });
        if (who == "Manager with MFA") _usersWithMfa.Add(OtherId);
        if (action == "transfer") _usersWithMfa.Add(MemberId); // The new owner needs it.
        var requesterRole = who == "Admin" ? Roles.Admin : Roles.User;

        var details = UpdateDto();
        details.Visibility = "Public"; // The current value: only "edit terms" changes it.
        Task Act() => action switch
        {
            "edit" => _service.UpdateOrganisationAsync(OrganisationId, details, requesterId, requesterRole),
            "edit terms" => _service.UpdateOrganisationAsync(OrganisationId, UpdateDto(), requesterId, requesterRole),
            "remove" => _service.RemoveFromOrganisationAsync(OrganisationId, requesterId, requesterRole, MemberId),
            "assign" => _service.ChangeMemberRoleAsync(OrganisationId, requesterId, requesterRole, MemberId, "Guide"),
            "transfer" => _service.TransferOwnershipAsync(OrganisationId, requesterId, requesterRole, MemberId),
            "delete" => _service.DeleteOrganisationAsync(OrganisationId, requesterId, requesterRole),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };

        if (Allowed(who).Contains(action))
        {
            await Act();
            await _organisations.Received(1).SaveChangesAsync();
        }
        else
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(Act);
            await _organisations.DidNotReceive().SaveChangesAsync();
        }
    }

    [Theory]
    [InlineData("Private", "Free", null, null)]
    [InlineData("Public", "Paid", 10d, null)]
    [InlineData("Public", "Free", 5d, null)]
    [InlineData("Public", "Free", null, 5d)]
    public async Task A_manager_cannot_change_the_visibility_plan_or_prices(string visibility, string plan, double? monthly, double? yearly)
    {
        AddOrganisation(o => o.Members.Single(m => m.MemberId == MemberId).Role = OrganisationMemberRole.Manager);
        _usersWithMfa.Add(MemberId);
        var dto = UpdateDto();
        (dto.Visibility, dto.SubscriptionType, dto.MonthlyPrice, dto.YearlyPrice) = (visibility, plan, (decimal?)monthly, (decimal?)yearly);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.UpdateOrganisationAsync(OrganisationId, dto, MemberId, Roles.User));
        await _organisations.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task A_manager_edits_a_paid_organisation_without_changing_its_prices()
    {
        var organisation = AddOrganisation(o =>
        {
            o.Members.Single(m => m.MemberId == MemberId).Role = OrganisationMemberRole.Manager;
            (o.SubscriptionType, o.MonthlyPrice) = (OrganisationSubscriptionType.Paid, 10.00m);
        });
        _usersWithMfa.Add(MemberId);
        var dto = UpdateDto();
        (dto.Visibility, dto.SubscriptionType, dto.MonthlyPrice) = ("Public", "Paid", 10m);

        await _service.UpdateOrganisationAsync(OrganisationId, dto, MemberId, Roles.User);
        Assert.Equal("Renamed", organisation.OrganisationName);

        dto.MonthlyPrice = 11m;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.UpdateOrganisationAsync(OrganisationId, dto, MemberId, Roles.User));
    }

    public static TheoryData<OrganisationMemberRole> EveryRole => new(AllRoles);

    [Theory]
    [MemberData(nameof(EveryRole))]
    public async Task A_manager_removes_everyone_except_the_owner_and_managers(OrganisationMemberRole target)
    {
        AddOrganisation(o =>
        {
            o.Members.Add(new OrganisationMember { MemberId = OtherId, Role = OrganisationMemberRole.Manager });
            if (target != OrganisationMemberRole.Owner) o.Members.Single(m => m.MemberId == MemberId).Role = target;
        });
        _usersWithMfa.Add(OtherId);
        Task Remove() => _service.RemoveFromOrganisationAsync(OrganisationId, OtherId, Roles.User, target == OrganisationMemberRole.Owner ? OwnerId : MemberId);

        if (target == OrganisationMemberRole.Owner) await Assert.ThrowsAsync<InvalidOperationException>(Remove);
        else if (target == OrganisationMemberRole.Manager) await Assert.ThrowsAsync<UnauthorizedAccessException>(Remove);
        else await Remove();

        var isRemoved = target is not (OrganisationMemberRole.Owner or OrganisationMemberRole.Manager);
        _organisations.Received(isRemoved ? 1 : 0).RemoveMember(Arg.Any<OrganisationMember>());
    }

    [Theory]
    [MemberData(nameof(EveryRole))]
    public async Task The_owner_gives_every_role_except_owner_and_can_take_it_back(OrganisationMemberRole role)
    {
        var member = AddOrganisation().Members.Single(m => m.MemberId == MemberId);
        if (role == OrganisationMemberRole.Participant) member.Role = OrganisationMemberRole.Driver;
        Task Change(OrganisationMemberRole newRole) => _service.ChangeMemberRoleAsync(OrganisationId, OwnerId, Roles.User, MemberId, newRole.ToString());

        if (role == OrganisationMemberRole.Owner)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => Change(role));
            Assert.Equal(OrganisationMemberRole.Participant, member.Role);
            _emails.DidNotReceiveWithAnyArgs().Enqueue(default!);
            return;
        }

        await Change(role);
        Assert.Equal(role, member.Role);
        await Change(OrganisationMemberRole.Participant);
        Assert.Equal(OrganisationMemberRole.Participant, member.Role);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("Boss")]
    [InlineData("")]
    [InlineData("Guide, Driver")]
    public async Task Only_names_from_the_list_are_accepted(string role)
    {
        AddOrganisation();
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ChangeMemberRoleAsync(OrganisationId, OwnerId, Roles.User, MemberId, role));
        await _organisations.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task Nobody_changes_their_own_role_or_the_role_of_a_stranger()
    {
        AddOrganisation(o => o.Members.Single(m => m.MemberId == MemberId).Role = OrganisationMemberRole.Manager);
        _usersWithMfa.Add(MemberId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ChangeMemberRoleAsync(OrganisationId, OwnerId, Roles.User, OwnerId, "Guide"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ChangeMemberRoleAsync(OrganisationId, MemberId, Roles.User, MemberId, "Guide"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ChangeMemberRoleAsync(OrganisationId, OwnerId, Roles.User, StrangerId, "Guide"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_role_change_is_audited_and_the_member_is_told(bool hasMfa)
    {
        AddOrganisation(o => o.OrganisationName = "<b>Tours</b>");
        if (hasMfa) _usersWithMfa.Add(MemberId);

        await _service.ChangeMemberRoleAsync(OrganisationId, OwnerId, Roles.User, MemberId, "Manager");
        await _service.ChangeMemberRoleAsync(OrganisationId, OwnerId, Roles.User, MemberId, "manager"); // Nothing changes.

        await _audit.Received(1).AddAsync(Arg.Is<AuditLog>(a => a.Action == AuditAction.OrganisationRoleChanged && a.UserId == OwnerId
            && a.EntityId == "1" && a.OldValues!.Contains("Participant") && a.NewValues!.Contains("Manager") && a.NewValues.Contains("user20")));
        _emails.Received(1).Enqueue(Arg.Is<QueuedEmail>(e => e.To == "user20@example.test" && e.HtmlBody.Contains("&lt;b&gt;Tours&lt;/b&gt; is now Manager")
            && e.HtmlBody.Contains("needs two-factor authentication") != hasMfa));
    }

    [Fact]
    public async Task No_email_is_sent_when_saving_fails()
    {
        AddOrganisation();
        _organisations.SaveChangesAsync().Returns(Task.FromException(new TimeoutException()));

        await Assert.ThrowsAsync<TimeoutException>(() => _service.ChangeMemberRoleAsync(OrganisationId, OwnerId, Roles.User, MemberId, "Guide"));
        _emails.DidNotReceiveWithAnyArgs().Enqueue(default!);
    }

    [Fact]
    public async Task A_manager_cannot_change_an_inactive_organisation_but_the_owner_can()
    {
        AddOrganisation(o =>
        {
            o.Status = OrganisationStatus.Canceled;
            o.Members.Add(new OrganisationMember { MemberId = OtherId, Role = OrganisationMemberRole.Manager });
        });
        _usersWithMfa.Add(OtherId);

        foreach (var action in new[] { "update", "remove" })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Run(action, OtherId, Roles.User));
            await Run(action, OwnerId, Roles.User);
        }
    }

    [Theory]
    [InlineData(OwnerId, new[] { MemberId })]
    [InlineData(MemberId, new[] { MemberId })]
    [InlineData(OtherId, new int[0])]
    [InlineData(StrangerId, new int[0])]
    public async Task Only_the_owner_and_the_manager_see_who_waits_for_mfa(int requesterId, int[] expected)
    {
        _usersWithMfa.Add(OtherId); // Another manager, who is not waiting.
        AllowAccess(requesterId, hasMembership: true);
        _organisations.GetMembersAsync(OrganisationId, 1, 10).Returns((new List<OrganisationMemberDTO>
        {
            new() { MemberId = OwnerId, Role = "Owner" }, new() { MemberId = MemberId, Role = "Manager" },
            new() { MemberId = OtherId, Role = "Manager" }, new() { MemberId = StrangerId, Role = "Participant" }
        }, 4));

        var members = (await _service.GetMembersAsync(OrganisationId, requesterId, 1, 10)).Items;

        Assert.Equal(expected, members.Where(m => m.IsWaitingForMfa != null).Select(m => m.MemberId));
    }

    [Fact]
    public async Task The_owner_gets_the_roles_with_descriptions()
    {
        AddOrganisation();

        var roles = await _service.GetAssignableRolesAsync(OrganisationId, OwnerId, Roles.User);

        Assert.Equal(["Manager", "Organiser", "Guide", "Driver", "Participant"], roles.Select(r => r.Role));
        Assert.Equal(["Manager"], roles.Where(r => r.RequiresMfa).Select(r => r.Role));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetAssignableRolesAsync(OrganisationId, MemberId, Roles.User));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetAssignableRolesAsync(OrganisationId, AdminId, Roles.Admin));
    }
    #endregion

    [Fact]
    public async Task Transfer_swaps_owner_and_participant_roles()
    {
        var organisation = AddOrganisation();
        _usersWithMfa.Add(MemberId);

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

        var result = await _service.GetOrganisationsAsync(new OrganisationFilterDTO { Page = page, PageSize = size }, requesterId: 0);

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
