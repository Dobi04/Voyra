using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Interfaces.Repositories;

public interface IUserRepository
{
    #region Query Methods
    Task<User?> FindByUsernameAsync(string username);
    Task<User?> FindByEmailAsync(string email);
    Task<User?> FindByIdAsync(int id);
    Task<int?> GetSessionVersionAsync(int id);
    Task<PendingUserRegistration?> FindPendingByUsernameAsync(string username);
    Task<PendingUserRegistration?> FindPendingByEmailAsync(string email);
    #endregion

    #region Command Methods
    Task Add(User user);
    Task AddPendingAsync(PendingUserRegistration registration);
    Task RemovePendingAsync(PendingUserRegistration registration);
    Task SaveChangesAsync();

    /// <summary>
    /// Saves a user whose SessionVersion was increased. If another request has increased it too, uses an even higher
    /// number, so the sessions from that request are revoked as well.
    /// </summary>
    Task SaveAndRevokeSessionsAsync(User user);
    #endregion
}
