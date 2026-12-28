using ExcursionSaaS.Domain.Enums.Users;
using System.Text.Json.Serialization;

namespace ExcursionSaaS.Application.DTOs.GoogleDTOs
{
    /// <summary>What the frontend shows after the return from Google.</summary>
    public enum GoogleStep
    {
        /// <summary>There is nothing to continue. The message says why.</summary>
        Error,
        SignedIn,
        MfaRequired,
        /// <summary>The account is deleted, and the user can restore it.</summary>
        RestoreRequired,
        ChooseUsername,
        EnterPassword,
        /// <summary>A signed-in user wants to connect this Google account, and must confirm their identity.</summary>
        Connect,
        /// <summary>The Google confirmation for Action is ready.</summary>
        Confirmed
    }

    public class GoogleResultDTO
    {
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public GoogleStep Step { get; set; }
        public string? Message { get; set; }
        /// <summary>Always a path inside the application.</summary>
        public string ReturnPath { get; set; } = "/";

        public string? Email { get; set; }
        public string? Name { get; set; }
        public string? Surname { get; set; }
        public string? SuggestedUsername { get; set; }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public IdentityAction? Action { get; set; }
    }
}
