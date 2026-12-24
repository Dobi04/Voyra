using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.AuthDTOs
{
    public class ResetPasswordDTO
    {
        [Required, EmailAddress, StringLength(100)]
        public string Email { get; set; } = string.Empty;

        [Required, StringLength(20)]
        public string Code { get; set; } = string.Empty;

        // The same rules as in RegistrationDTO.
        [Required, StringLength(72, MinimumLength = 8)]
        public string NewPassword { get; set; } = string.Empty;
    }
}
