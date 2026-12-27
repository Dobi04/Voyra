namespace ExcursionSaaS.Application.DTOs.MfaDTOs
{
    /// <summary>What an authenticator app needs. Shown once, during the setup.</summary>
    public class MfaSetupDTO
    {
        /// <summary>The content of the QR code.</summary>
        public string Uri { get; set; } = string.Empty;

        /// <summary>The same key for typing by hand.</summary>
        public string ManualKey { get; set; } = string.Empty;

        public DateTime ExpiresAt { get; set; }
    }
}
