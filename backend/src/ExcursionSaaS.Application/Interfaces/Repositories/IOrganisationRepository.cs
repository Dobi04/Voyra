using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;

namespace ExcursionSaaS.Application.Interfaces.Repositories;

public interface IOrganisationRepository
{
    #region Query Methods
    Task<Organisation?> GetOrganisationByIdAsync(int organisationId);
    /// <summary>Without members whose accounts are deleted. The list in the entity contains them too.</summary>
    Task<int> CountActiveMembersAsync(int organisationId);
    Task<OrganisationAccessProjectionDTO?> GetAccessAsync(int organisationId, int userId);
    Task<(List<OrganisationMemberDTO> Items, int TotalCount)> GetMembersAsync(int organisationId, int page, int pageSize);
    Task<List<OrganisationSummaryProjectionDTO>> GetTopByPopularityAsync(int count);
    Task<List<OrganisationSummaryProjectionDTO>> GetPublicActiveByCordinatesAsync(double latitude, double longitude, int count);
    Task<List<JoinedOrganisationProjectionDTO>> GetMembershipsByUserAsync(int memberId);
    Task<List<OrganisationSummaryProjectionDTO>> GetOwnedByUserAsync(int ownerId);
    Task<int> CountOwnedByUserAsync(int ownerId);
    /// <summary>Whether the user has one of these roles in any organisation.</summary>
    Task<bool> HasAnyRoleAsync(int userId, IReadOnlyCollection<OrganisationMemberRole> roles);
    /// <summary>In which of these organisations the user has one of the roles.</summary>
    Task<List<int>> FindWithRoleAsync(int userId, IReadOnlyCollection<OrganisationMemberRole> roles, IReadOnlyCollection<int> organisationIds);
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
    /// <summary>
    /// The same for an organisation and, if given, one user. The organisation is always locked first, so that two
    /// requests never wait for each other.
    /// </summary>
    Task ExecuteWithOrganisationLockAsync(int organisationId, int? userId, Func<Task> action);
    #endregion
}
