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

        /// <summary>The login was correct, but the account is deleted. There is no session until the user confirms restoring it.</summary>
        public bool RestoreRequired { get; set; }

        // Only for the controller, which puts them in cookies.
        [JsonIgnore]
        public string MfaToken { get; set; } = string.Empty;
        [JsonIgnore]
        public string RestoreToken { get; set; } = string.Empty;
    }
}