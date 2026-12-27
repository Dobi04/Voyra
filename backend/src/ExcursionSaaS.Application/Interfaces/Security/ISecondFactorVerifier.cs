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
    /// Checks both factors and uses up the code from the authenticator app or the recovery code. Every action shares
    /// one limit for each account. A wrong first factor does not use up the code.
    /// </summary>
    /// <param name="user">An account with MFA turned on.</param>
    /// <param name="code">What the user typed.</param>
    /// <param name="operation">The action, for the audit log.</param>
    /// <param name="firstFactor">The password or the Google confirmation.</param>
    /// <returns>Null when something is wrong. The failure is already recorded in the audit log.</returns>
    /// <exception cref="Exceptions.TooManyAttemptsException">The limit was reached.</exception>
    Task<SecondFactor?> VerifyAsync(User user, string code, string operation, FirstFactor firstFactor);
}
