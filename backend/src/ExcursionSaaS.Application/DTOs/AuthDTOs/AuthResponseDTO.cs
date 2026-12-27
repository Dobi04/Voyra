using System.Text.Json.Serialization;

namespace ExcursionSaaS.Application.DTOs.AuthDTOs
{
    public class AuthResponseDTO
    {
        public string Token { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;

        /// <summary>The password was correct, but there is no session until the second step succeeds.</summary>
        public bool MfaRequired { get; set; }

        // Only for the controller, which puts it in a cookie.
        [JsonIgnore]
        public string MfaToken { get; set; } = string.Empty;
    }
}