using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Interfaces.Security;

/// <summary>What the database says about a signed-in user right now, whatever the token contains.</summary>
/// <param name="MustSetUpMfa">The user may only set up MFA, sign out or delete the account.</param>
public sealed record ValidSession(Roles Role, bool MustSetUpMfa);

public interface ISessionValidator
{
    /// <summary>The token claim that holds the user's session version.</summary>
    const string VersionClaim = "session_version";

    /// <summary>Null when the account no longer exists, is deactivated, or its sessions were revoked after the token was issued.</summary>
    Task<ValidSession?> ValidateAsync(string? userId, string? sessionVersion);
}
