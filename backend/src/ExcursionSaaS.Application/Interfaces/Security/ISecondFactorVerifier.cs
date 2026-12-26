using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Interfaces.Security;

public enum SecondFactor
{
    AuthenticatorApp,
    RecoveryCode
}

public interface ISecondFactorVerifier
{
    /// <summary>
    /// Uses up a code from the authenticator app or a recovery code. Every action shares one limit for each account.
    /// With a password, both must be correct, and a wrong password does not use up the code.
    /// </summary>
    /// <param name="user">An account with MFA turned on.</param>
    /// <param name="code">What the user typed.</param>
    /// <param name="operation">The action, for the audit log.</param>
    /// <param name="password">The password, when the action requires it too.</param>
    /// <returns>Null when something is wrong. The failure is already recorded in the audit log.</returns>
    /// <exception cref="Exceptions.TooManyAttemptsException">The limit was reached.</exception>
    Task<SecondFactor?> VerifyAsync(User user, string code, string operation, string? password = null);
}
