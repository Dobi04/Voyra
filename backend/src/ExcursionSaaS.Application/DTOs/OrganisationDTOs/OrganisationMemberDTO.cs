using System.Text.Json.Serialization;

namespace ExcursionSaaS.Application.DTOs.OrganisationDTOs
{
    /// <summary>A member as other members see them. Never add the email, name or surname.</summary>
    public class OrganisationMemberDTO
    {
        /// <summary>The user's id, which the endpoints for removing and transferring expect.</summary>
        public int MemberId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public DateTime JoinedAt { get; set; }

        /// <summary>
        /// True when the role has no additional rights until the member turns on MFA. Sent only to the owner and to that
        /// member. Left out for everyone else, because it says whose account is less protected.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? IsWaitingForMfa { get; set; }
    }
}
