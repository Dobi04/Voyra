using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Interfaces.Repositories;

/// <summary>The rows that an action needs to itself.</summary>
public sealed record RowLocks(IReadOnlyCollection<int> OrganisationIds, IReadOnlyCollection<int> UserIds);

/// <summary>Someone who gets an email about an organisation.</summary>
public sealed record MemberContact(int UserId, string Name, string Email);

/// <summary>Deleted accounts, and offers to take over organisations.</summary>
public interface IOwnershipRepository
{
    #region Locks
    /// <summary>
    /// Runs the action in a transaction, after locking all rows in the only order that is allowed everywhere:
    /// organisations by ID, then users by ID. The rows are looked up again once they are locked. If other rows are needed
    /// by then, or MySQL reports a deadlock, everything starts again, so the action must not have effects outside the database.
    /// Entities loaded before are forgotten: the action must load what it changes.
    /// </summary>
    Task<T> ExecuteWithLocksAsync<T>(Func<Task<RowLocks>> findRows, Func<Task<T>> action);

    /// <summary>The organisations that the user owns or has an open offer for.</summary>
    Task<List<int>> GetAffectedOrganisationIdsAsync(int userId);

    /// <summary>Everyone who can get an offer for these organisations without being chosen by the owner.</summary>
    Task<List<int>> GetManagerIdsAsync(IReadOnlyCollection<int> organisationIds);

    Task<List<int>> GetActiveAdminIdsAsync();
    #endregion

    #region Organisations and Members
    /// <summary>With their owners, and in the order in which they were created.</summary>
    Task<List<Organisation>> GetOwnedAsync(int ownerId);
    Task<List<MemberContact>> GetActiveMembersAsync(int organisationId);
    Task<User?> FindActiveMemberAsync(int organisationId, int userId);

    /// <summary>
    /// The active member who is next in line, or null. The highest role comes first, then the longest membership.
    /// Whoever got an offer since the owner deleted the account is skipped.
    /// </summary>
    Task<User?> FindNextCandidateAsync(int organisationId, IReadOnlyList<OrganisationMemberRole> roles, DateTime since);
    #endregion

    #region Offers
    Task<OwnershipOffer?> FindOfferAsync(int offerId);
    Task<OwnershipOffer?> FindPendingOfferAsync(int organisationId);
    /// <summary>With their organisations, for the page and for closing them.</summary>
    Task<List<OwnershipOffer>> GetPendingOffersAsync(int candidateId);
    /// <summary>How many times the owner has offered the organisation since then, whatever became of the offers.</summary>
    Task<int> CountTransferOffersAsync(int organisationId, DateTime since);
    void Add(OwnershipOffer offer);
    Task SaveChangesAsync();
    #endregion

    #region Maintenance
    /// <summary>
    /// Organisations whose open offer has ended or no longer has the right candidate, and those without an owner that have
    /// no open offer.
    /// </summary>
    Task<List<int>> FindOrganisationsToProcessAsync(DateTime now, IReadOnlyList<OrganisationMemberRole> roles);
    Task<List<int>> FindOffersToRemindAsync(DateTime now, DateTime expiresBefore);
    /// <summary>False when another instance has already sent the reminder, or the offer has been closed.</summary>
    Task<bool> TryMarkRemindedAsync(int offerId, DateTime now);
    Task<List<int>> FindDueAccountIdsAsync(DateTime now);

    /// <summary>What must be locked to delete the account: also organisations of other people where the user owns events, and their owners.</summary>
    Task<RowLocks> GetRowsForPermanentDeletionAsync(int userId);

    /// <summary>
    /// Deletes the user with everything that belongs to them, and removes their personal data from the audit log. Must run
    /// inside ExecuteWithLocksAsync. Nothing here passes through the audit interceptor, which would record the deleted values.
    /// </summary>
    Task DeletePermanentlyAsync(User user);

    Task<bool> IsLogoUsedAsync(string url);

    /// <summary>Deletes older audit entries in small steps. Returns how many.</summary>
    Task<int> DeleteAuditLogsBeforeAsync(DateTime limit, CancellationToken cancellationToken);
    #endregion
}
