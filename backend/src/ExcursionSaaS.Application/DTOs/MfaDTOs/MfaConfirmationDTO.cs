using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.MfaDTOs
{
    /// <summary>
    /// Confirms identity: the password, and a code from email, the authenticator app or the recovery codes. An account
    /// without a password leaves it empty, and the API reads the Google confirmation from its cookie.
    /// </summary>
    public class MfaConfirmationDTO
    {
        [MaxLength(128)]
        public string? Password { get; set; }

        [Required, StringLength(40)]
        public string Code { get; set; } = string.Empty;
    }
}
