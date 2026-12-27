using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.GoogleDTOs
{
    /// <summary>The same rules as in RegistrationDTO. The email comes from Google and cannot be sent here.</summary>
    public class GoogleRegistrationDTO
    {
        [Required, StringLength(100)]
        public string Name { get; set; } = string.Empty;
        [Required, StringLength(100)]
        public string Surname { get; set; } = string.Empty;
        [Required, StringLength(50, MinimumLength = 3)]
        public string Username { get; set; } = string.Empty;
    }
}
