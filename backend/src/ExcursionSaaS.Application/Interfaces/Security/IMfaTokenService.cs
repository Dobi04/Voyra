using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Interfaces.Security;

/// <param name="UserId">The account that is signing in.</param>
/// <param name="SessionVersion">Refuses the token after the sessions of the account were revoked.</param>
/// <param name="IsGoogle">The first step was a sign-in with Google.</param>
/// <param name="GoogleSubjectToConnect">A Google account to connect after the second step, because its first step was the password.</param>
public sealed record MfaTokenClaims(int UserId, int SessionVersion, bool IsGoogle = false, string? GoogleSubjectToConnect = null);

/// <summary>
/// Proves for a few minutes that the first step of a login was correct. It is not a session: it has its own signing
/// key and audience, so no other endpoint accepts it.
/// </summary>
public interface IMfaTokenService
{
    const int ValidityMinutes = 5;

    string Generate(User user, bool isGoogle = false, string? googleSubjectToConnect = null);

    /// <summary>Returns null when the token is missing, wrong or expired.</summary>
    MfaTokenClaims? Read(string? token);
}
