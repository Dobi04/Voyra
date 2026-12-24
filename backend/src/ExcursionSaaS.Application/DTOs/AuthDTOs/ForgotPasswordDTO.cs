using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.AuthDTOs
{
    public class ForgotPasswordDTO
    {
        [Required, EmailAddress, StringLength(100)]
        public string Email { get; set; } = string.Empty;
    }
}
