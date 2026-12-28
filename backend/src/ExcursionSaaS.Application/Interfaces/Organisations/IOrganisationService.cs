using ExcursionSaaS.Application.DTOs.Common;
using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Interfaces.Organisations;

public interface IOrganisationService
{
    #region Query Methods
    Task<List<OrganisationSummaryDTO>> GetTopOrganisationsAsync(double? latitude, double? longitude, int count, int requesterId);
    Task<PagedResponseDTO<OrganisationSummaryDTO>> GetOrganisationsAsync(OrganisationFilterDTO filter, int requesterId);
    Task<OrganisationDetailsDTO> GetOrganisationByIdAsync(int organisationId, int requesterId);
    Task<PagedResponseDTO<OrganisationMemberDTO>> GetMembersAsync(int organisationId, int requesterId, int page, int pageSize);
    Task<List<JoinedOrganisationDTO>> GetJoinedOrganisationsAsync(int requesterId);
    Task<List<OrganisationSummaryDTO>> GetOwnedOrganisationsAsync(int requesterId);
    Task<List<AssignableRoleDTO>> GetAssignableRolesAsync(int organisationId, int requesterId, Roles requesterRole);
    #endregion

    #region Command Methods
    Task<OrganisationDetailsDTO> CreateOrganisationAsync(CreateOrganisationDTO createDto, int requesterId, Roles requesterRole);
    Task UpdateOrganisationAsync(int id, UpdateOrganisationDTO updateDto, int requesterId, Roles requesterRole);
    Task DeleteOrganisationAsync(int id, int requesterId, Roles requesterRole);
    Task JoinOrganisationAsync(int organisationId, int requesterId);
    Task LeaveOrganisationAsync(int organisationId, int requesterId);
    Task RemoveFromOrganisationAsync(int organisationId, int requesterId, Roles requesterRole, int memberToRemoveId);
    /// <summary>Offers the ownership to a member, who must accept it.</summary>
    Task OfferOwnershipAsync(int organisationId, int requesterId, Roles requesterRole, int newOwnerId);
    Task ChangeMemberRoleAsync(int organisationId, int requesterId, Roles requesterRole, int memberId, string role);
    #endregion
}
