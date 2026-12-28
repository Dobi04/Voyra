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

public sealed record OrganisationRoleRules
{
    /// <summary>Shown when assigning the role and in the email. Describe only what already works.</summary>
    public required string Description { get; init; }

    /// <summary>Until MFA is on, the person has only the rights of a participant and cannot turn MFA off afterwards.</summary>
    public required bool RequiresMfa { get; init; }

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
        RequiresMfa = false,
        Actions = []
    };

    public static readonly IReadOnlyDictionary<OrganisationMemberRole, OrganisationRoleRules> Rules =
        new Dictionary<OrganisationMemberRole, OrganisationRoleRules>
        {
            [OrganisationMemberRole.Owner] = new()
            {
                Description = "Can do everything in the organisation.",
                RequiresMfa = false, // Not decided for owners yet, see issue #30.
                Actions = Enum.GetValues<OrganisationAction>(),
                WorksWhileInactive = true,
                AssignableRoles = EveryoneButOwner,
                RemovableRoles = EveryoneButOwner
            },
            [OrganisationMemberRole.Manager] = new()
            {
                Description = "Can edit the name, logo, description and type, and remove members other than the owner and managers.",
                RequiresMfa = true,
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

    /// <summary>Administrators manage every organisation, but only its owner assigns roles.</summary>
    public static readonly OrganisationRoleRules Administrator = new()
    {
        Description = "Administrator of the application.",
        RequiresMfa = false, // The account role decides this, see MfaPolicy.
        Actions = [.. Enum.GetValues<OrganisationAction>().Where(action => action != OrganisationAction.AssignRoles)],
        WorksWhileInactive = true,
        RemovableRoles = EveryoneButOwner
    };

    public static readonly IReadOnlyCollection<OrganisationMemberRole> RolesRequiringMfa =
        [.. Enum.GetValues<OrganisationMemberRole>().Where(role => For(role).RequiresMfa)];

    /// <summary>Who takes over when the owner deletes their account without choosing anyone, the most senior role first.</summary>
    public static readonly IReadOnlyList<OrganisationMemberRole> SuccessorRoles = [OrganisationMemberRole.Manager];

    /// <summary>A role without a decision gets no rights and requires MFA, so forgetting to add one is safe.</summary>
    public static OrganisationRoleRules For(OrganisationMemberRole role) =>
        Rules.TryGetValue(role, out var rules) ? rules : Participant with { RequiresMfa = true };

    /// <summary>What the role allows right now. A role that waits for MFA counts as a participant.</summary>
    public static OrganisationRoleRules GetEffective(OrganisationMemberRole role, bool hasMfa)
    {
        var rules = For(role);
        return rules.RequiresMfa && !hasMfa ? Participant : rules;
    }
}
