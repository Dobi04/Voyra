using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.MfaDTOs
{
    /// <summary>Confirms identity: the password, and a code from email, the authenticator app or the recovery codes.</summary>
    public class MfaConfirmationDTO
    {
        [Required, MaxLength(128)]
        public string Password { get; set; } = string.Empty;

        [Required, StringLength(40)]
        public string Code { get; set; } = string.Empty;
    }
}
