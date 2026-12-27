using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Interfaces.Security;

/// <summary>What a signed-in user sent to confirm their identity.</summary>
/// <param name="Password">Needed when the account has a password.</param>
/// <param name="Code">From the authenticator app, the recovery codes or an email.</param>
/// <param name="GoogleProof">The content of the cookie with the Google confirmation. Needed without a password.</param>
public sealed record IdentityConfirmation(string? Password, string? Code, string? GoogleProof);

/// <summary>
/// The only place that decides what confirms identity before a sensitive action:
/// <list type="bullet">
/// <item>with MFA: the password and a code from the app or a recovery code;</item>
/// <item>without MFA: the password and a code from an email;</item>
/// <item>an account without a password uses a new Google sign-in instead of the password. Without MFA, only the MFA
/// setup needs an emailed code too.</item>
/// </list>
/// </summary>
public interface IIdentityConfirmationService
{
    /// <summary>Uses up the codes and the Google confirmation, but only when everything is correct.</summary>
    /// <exception cref="Exceptions.TooManyAttemptsException">The limit was reached.</exception>
    Task<bool> ConfirmAsync(User user, IdentityAction action, IdentityConfirmation confirmation);
}
