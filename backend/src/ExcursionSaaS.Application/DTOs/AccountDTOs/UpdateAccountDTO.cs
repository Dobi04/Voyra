using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.AccountDTOs
{
    // Only details that need no extra confirmation. Email and role must never be added here.
    public class UpdateAccountDTO
    {
        [Required, StringLength(100)]
        public string Name { get; set; } = string.Empty;

        [Required, StringLength(100)]
        public string Surname { get; set; } = string.Empty;
    }
}
