using ExcursionSaaS.Domain.Enums.Organisations;

namespace ExcursionSaaS.Application.DTOs.OrganisationDTOs
{
    /// <summary>What decides whether one user may open an organisation, without loading its members.</summary>
    public class OrganisationAccessProjectionDTO
    {
        public int OwnerId { get; set; }
        public OrganisationVisibility Visibility { get; set; }
        public OrganisationStatus Status { get; set; }
        public bool IsSuspended { get; set; }
        public bool HasMembership { get; set; }
    }
}
