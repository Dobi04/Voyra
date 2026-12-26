using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Interfaces.Security;

public sealed record MfaTokenClaims(int UserId, int SessionVersion);

/// <summary>
/// Proves for a few minutes that the password was correct. It is not a session: it has its own signing key and
/// audience, so no other endpoint accepts it.
/// </summary>
public interface IMfaTokenService
{
    const int ValidityMinutes = 5;

    string Generate(User user);

    /// <summary>Returns null when the token is missing, wrong or expired.</summary>
    MfaTokenClaims? Read(string? token);
}
