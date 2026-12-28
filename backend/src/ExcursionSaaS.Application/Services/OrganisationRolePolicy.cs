using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;

namespace ExcursionSaaS.Application.Services;

/// <summary>What someone may do in an organisation beyond what every member may.</summary>
public enum OrganisationAction
{
    /// <summary>The name, logo, description, type and location.</summary>
    EditDetails,
    /// <summary>The visibility, plan and prices.</summary>
    EditTerms,
    RemoveMembers,
    AssignRoles,
    TransferOwnership,
    Delete
}

/// <summary>What a role loses while its holder has no MFA. Any value except None also means that MFA cannot be turned off.</summary>
public enum MfaRequirement
{
    None,
    /// <summary>The person has only the rights of a participant, and is reminded.</summary>
    ForRights,
    /// <summary>The person can do nothing in the whole application except set up MFA.</summary>
    ForApplication
}

public sealed record OrganisationRoleRules
{
    /// <summary>Shown when assigning the role and in the email. Describe only what already works.</summary>
    public required string Description { get; init; }

    public required MfaRequirement Mfa { get; init; }

    public bool RequiresMfa => Mfa != MfaRequirement.None;

    public required IReadOnlyCollection<OrganisationAction> Actions { get; init; }

    /// <summary>The roles this one may give, and also take away. Matters only together with AssignRoles.</summary>
    public IReadOnlyCollection<OrganisationMemberRole> AssignableRoles { get; init; } = [];

    /// <summary>The members this role may remove. Matters only together with RemoveMembers.</summary>
    public IReadOnlyCollection<OrganisationMemberRole> RemovableRoles { get; init; } = [];

    /// <summary>Whether the actions also work while the organisation is not active.</summary>
    public bool WorksWhileInactive { get; init; }

    public bool Can(OrganisationAction action) => Actions.Contains(action);
}

/// <summary>
/// The only place that decides what each role in an organisation may do, who assigns it and whether it needs MFA.
/// Services ask for an action and never compare role names,
/// except for Owner, which only a transfer changes.
/// </summary>
public static class OrganisationRolePolicy
{
    // The owner is never here: that role changes only by transferring the ownership.
    private static readonly OrganisationMemberRole[] EveryoneButOwner =
    [
        OrganisationMemberRole.Manager, OrganisationMemberRole.Organiser, OrganisationMemberRole.Guide,
        OrganisationMemberRole.Driver, OrganisationMemberRole.Participant
    ];

    private static readonly OrganisationRoleRules Participant = new()
    {
        Description = "Can see the organisation and its members.",
        Mfa = MfaRequirement.None,
        Actions = []
    };

    public static readonly IReadOnlyDictionary<OrganisationMemberRole, OrganisationRoleRules> Rules =
        new Dictionary<OrganisationMemberRole, OrganisationRoleRules>
        {
            [OrganisationMemberRole.Owner] = new()
            {
                Description = "Can do everything in the organisation.",
                Mfa = MfaRequirement.ForApplication,
                Actions = Enum.GetValues<OrganisationAction>(),
                WorksWhileInactive = true,
                AssignableRoles = EveryoneButOwner,
                RemovableRoles = EveryoneButOwner
            },
            [OrganisationMemberRole.Manager] = new()
            {
                Description = "Can edit the name, logo, description and type, and remove members other than the owner and managers.",
                Mfa = MfaRequirement.ForRights,
                Actions = [OrganisationAction.EditDetails, OrganisationAction.RemoveMembers],
                RemovableRoles =
                [
                    OrganisationMemberRole.Organiser, OrganisationMemberRole.Guide,
                    OrganisationMemberRole.Driver, OrganisationMemberRole.Participant
                ]
            },
            [OrganisationMemberRole.Organiser] = Participant with { Description = "Marks an organiser. Has the same rights as a participant for now." },
            [OrganisationMemberRole.Guide] = Participant with { Description = "Marks a guide. Has the same rights as a participant for now." },
            [OrganisationMemberRole.Driver] = Participant with { Description = "Marks a driver. Has the same rights as a participant for now." },
            [OrganisationMemberRole.Participant] = Participant
        };

    /// <summary>Administrators manage every organisation, but only its owner assigns roles and gives it to someone else.</summary>
    public static readonly OrganisationRoleRules Administrator = new()
    {
        Description = "Administrator of the application.",
        Mfa = MfaRequirement.None, // The account role decides this, see MfaPolicy.
        Actions = [.. Enum.GetValues<OrganisationAction>().Where(action => action is not (OrganisationAction.AssignRoles or OrganisationAction.TransferOwnership))],
        WorksWhileInactive = true,
        RemovableRoles = EveryoneButOwner
    };

    public static readonly IReadOnlyCollection<OrganisationMemberRole> RolesRequiringMfa =
        [.. Enum.GetValues<OrganisationMemberRole>().Where(role => For(role).RequiresMfa)];

    public static readonly IReadOnlyCollection<OrganisationMemberRole> RolesBlockedWithoutMfa =
        [.. Enum.GetValues<OrganisationMemberRole>().Where(role => For(role).Mfa == MfaRequirement.ForApplication)];

    /// <summary>Blocked roles are not here: they see the setup at every sign-in.</summary>
    public static readonly IReadOnlyCollection<OrganisationMemberRole> RolesRemindedAboutMfa =
        [.. Enum.GetValues<OrganisationMemberRole>().Where(role => For(role).Mfa == MfaRequirement.ForRights)];

    /// <summary>Who takes over when the owner deletes their account without choosing anyone, the most senior role first.</summary>
    public static readonly IReadOnlyList<OrganisationMemberRole> SuccessorRoles = [OrganisationMemberRole.Manager];

    /// <summary>A role without a decision gets no rights and requires MFA, so forgetting to add one is safe.</summary>
    public static OrganisationRoleRules For(OrganisationMemberRole role) =>
        Rules.TryGetValue(role, out var rules) ? rules : Participant with { Mfa = MfaRequirement.ForRights };

    /// <summary>Checked before someone becomes an owner in any way, so that nobody is locked out by it.</summary>
    public static bool CanBecomeOwner(User user) => user.MfaEnabledAt != null || !For(OrganisationMemberRole.Owner).RequiresMfa;

    /// <summary>What the role allows right now. A role that waits for MFA counts as a participant.</summary>
    public static OrganisationRoleRules GetEffective(OrganisationMemberRole role, bool hasMfa)
    {
        var rules = For(role);
        return rules.RequiresMfa && !hasMfa ? Participant : rules;
    }
}
