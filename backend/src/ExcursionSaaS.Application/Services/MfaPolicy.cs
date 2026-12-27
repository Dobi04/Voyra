using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Services;

/// <summary>
/// The only place that decides which roles must use MFA. A role requires it unless it is listed here,
/// so forgetting to add a new role is safe.
/// </summary>
public static class MfaPolicy
{
    public static readonly IReadOnlyCollection<Roles> ExemptRoles = [Roles.User];

    public static bool IsRequired(Roles role) => !ExemptRoles.Contains(role);
}
