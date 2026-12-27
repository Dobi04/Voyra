namespace ExcursionSaaS.Application.DTOs.OrganisationDTOs
{
    /// <summary>A role that the requester may give to a member.</summary>
    public class AssignableRoleDTO
    {
        public string Role { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public bool RequiresMfa { get; set; }
    }
}
