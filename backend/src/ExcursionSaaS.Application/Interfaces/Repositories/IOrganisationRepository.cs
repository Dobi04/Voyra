using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Interfaces.Repositories;

public interface IOrganisationRepository
{
    #region Query Methods
    Task<Organisation?> GetOrganisationByIdAsync(int organisationId);
    Task<OrganisationAccessProjectionDTO?> GetAccessAsync(int organisationId, int userId);
    Task<(List<OrganisationMemberDTO> Items, int TotalCount)> GetMembersAsync(int organisationId, int page, int pageSize);
    Task<List<OrganisationSummaryProjectionDTO>> GetTopByPopularityAsync(int count);
    Task<List<OrganisationSummaryProjectionDTO>> GetPublicActiveByCordinatesAsync(double latitude, double longitude, int count);
    Task<List<JoinedOrganisationProjectionDTO>> GetMembershipsByUserAsync(int memberId);
    Task<List<OrganisationSummaryProjectionDTO>> GetOwnedByUserAsync(int ownerId);
    Task<int> CountOwnedByUserAsync(int ownerId);
    Task<(List<OrganisationSummaryProjectionDTO> Items, int TotalCount)> GetPagedAsync(string? search, string? type, int page, int pageSize);
    #endregion

    #region Command Methods
    Task AddAsync(Organisation organisation);
    Task AddMemberAsync(OrganisationMember member);
    void Remove(Organisation organisation);
    void RemoveMember(OrganisationMember member);
    Task SaveChangesAsync();
    /// <summary>
    /// Runs the action in a transaction that first locks the user's row, so actions for the same user run one
    /// at a time. The transaction is rolled back if the action throws.
    /// </summary>
    Task ExecuteWithUserLockAsync(int userId, Func<Task> action);
    #endregion
}
