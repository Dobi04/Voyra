using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.OrganisationDTOs
{
    public class ChangeMemberRoleDTO
    {
        /// <summary>The name of a role from the fixed list. Owner is given only by transferring the ownership.</summary>
        [Required, MaxLength(20)]
        public string Role { get; set; } = string.Empty;
    }
}
