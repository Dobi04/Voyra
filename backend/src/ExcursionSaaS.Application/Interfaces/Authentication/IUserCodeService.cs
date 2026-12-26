using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Interfaces.Authentication;

/// <summary>Single-use codes sent by email. A code works for one user and one purpose.</summary>
public interface IUserCodeService
{
    /// <summary>
    /// Creates a code that replaces the previous one. Returns null when the limit was reached or there is no user.
    /// The caller sends it.
    /// </summary>
    Task<string?> IssueAsync(User? user, UserCodePurpose purpose);

    /// <summary>Checks and uses up a code. An attempt is counted even when the code is wrong.</summary>
    /// <param name="user">Null takes about as long as a wrong code, so the time does not reveal accounts.</param>
    /// <param name="purpose">The action being confirmed.</param>
    /// <param name="code">What the user typed.</param>
    /// <param name="otherChecksPassed">False when something else, such as the password, is wrong. The code then stays valid.</param>
    Task<bool> TryUseAsync(User? user, UserCodePurpose purpose, string code, bool otherChecksPassed = true);
}
