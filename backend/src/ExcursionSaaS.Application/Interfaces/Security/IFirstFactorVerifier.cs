using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Interfaces.Security;

/// <summary>
/// What proves the first factor, before a code is checked. There is no way to leave it out: a caller that does not
/// check it must say that the login has already done so.
/// </summary>
public abstract record FirstFactor
{
    private FirstFactor() { }

    /// <summary>The first step of a login was correct: the password, or a sign-in with Google.</summary>
    public sealed record CheckedByLogin : FirstFactor;

    /// <summary>The password of an account that has one, or else a Google confirmation for this action.</summary>
    public sealed record PasswordOrGoogle(IdentityAction Action, string? Password, string? GoogleProof) : FirstFactor;
}

public interface IFirstFactorVerifier
{
    /// <summary>An account with a password always needs it, and one without always needs a Google confirmation.</summary>
    Task<bool> IsValidAsync(User user, FirstFactor factor);

    /// <summary>Uses up the Google confirmation. Returns false when another request has already used it.</summary>
    Task<bool> TryUseAsync(User user, FirstFactor factor);
}
