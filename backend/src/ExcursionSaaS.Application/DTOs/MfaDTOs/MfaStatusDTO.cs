namespace ExcursionSaaS.Application.DTOs.MfaDTOs
{
    public class MfaStatusDTO
    {
        public DateTime? EnabledAt { get; set; }

        /// <summary>The user's role requires MFA, so it cannot be turned off.</summary>
        public bool IsRequired { get; set; }

        /// <summary>Without a password, changes need a new Google sign-in instead.</summary>
        public bool HasPassword { get; set; }

        public int RecoveryCodesLeft { get; set; }
    }
}
