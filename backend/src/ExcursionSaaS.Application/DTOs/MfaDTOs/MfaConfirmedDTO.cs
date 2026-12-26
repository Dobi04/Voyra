using System.Text.Json.Serialization;

namespace ExcursionSaaS.Application.DTOs.MfaDTOs
{
    public class MfaConfirmedDTO
    {
        /// <summary>Empty after replacing the app, because the existing recovery codes stay valid.</summary>
        public List<string> RecoveryCodes { get; set; } = [];

        // Only for the controller: the other sessions were revoked, and this one continues with a new token.
        [JsonIgnore]
        public string Token { get; set; } = string.Empty;
    }
}
