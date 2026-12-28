using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Services;

/// <summary>
/// The only place that decides which account roles must use MFA. Roles in organisations are
/// in OrganisationRolePolicy. A role requires it unless it is listed here,
/// so forgetting to add a new role is safe. Without MFA, such an account can only set it up: see MfaSetupGate in the API.
/// </summary>
public static class MfaPolicy
{
    public static readonly IReadOnlyCollection<Roles> ExemptRoles = [Roles.User];

    public static bool IsRequired(Roles role) => !ExemptRoles.Contains(role);

    /// <summary>Whether the account can only set up MFA until it is on.</summary>
    /// <param name="hasBlockingRole">Whether the user has any of OrganisationRolePolicy.RolesBlockedWithoutMfa.</param>
    public static bool MustSetUp(Roles role, bool hasBlockingRole, bool hasMfa) => !hasMfa && (IsRequired(role) || hasBlockingRole);
}
