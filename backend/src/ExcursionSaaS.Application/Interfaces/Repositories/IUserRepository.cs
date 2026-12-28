using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Application.DTOs.AdminDTOs;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Interfaces.Repositories;

public enum SaveResult
{
    Saved,
    UsernameTaken,
    EmailTaken,
    GoogleAccountTaken,
    /// <summary>Another request changed the same account, or used the same Google ticket, first.</summary>
    Changed
}

/// <summary>Everything that is checked on each request, read with one query.</summary>
public sealed record ActiveSession(int Version, Roles Role, bool HasMfa, bool HasBlockingRole);

public interface IUserRepository
{
    #region Query Methods
    Task<User?> FindByUsernameAsync(string username);
    Task<User?> FindByEmailAsync(string email);
    Task<User?> FindByIdAsync(int id);
    Task<User?> FindByGoogleSubjectAsync(string subject);
    Task<int?> GetSessionVersionAsync(int id);
    /// <summary>Null also for a deactivated account.</summary>
    Task<ActiveSession?> FindActiveSessionAsync(int id, IReadOnlyCollection<OrganisationMemberRole> blockingRoles);
    /// <summary>How many times the user did this, according to the audit log.</summary>
    Task<int> CountAuditedAsync(int userId, AuditAction action, DateTime since);
    Task<PendingUserRegistration?> FindPendingByUsernameAsync(string username);
    Task<PendingUserRegistration?> FindPendingByEmailAsync(string email);
    Task<(List<AccountWithoutMfaDTO> Items, int TotalCount)> GetWithoutMfaAsync(IReadOnlyCollection<Roles> exemptRoles, int page, int pageSize);
    #endregion

    #region Command Methods
    Task Add(User user);
    Task AddPendingAsync(PendingUserRegistration registration);
    Task RemovePendingAsync(PendingUserRegistration registration);
    Task SaveChangesAsync();

    /// <summary>Saves everything in one transaction, and reports which other request was faster instead of throwing.</summary>
    Task<SaveResult> TrySaveChangesAsync();

    /// <summary>
    /// Saves a user whose SessionVersion was increased. If another request has increased it too, uses an even higher
    /// number, so the sessions from that request are revoked as well.
    /// </summary>
    Task SaveAndRevokeSessionsAsync(User user);
    #endregion
}
