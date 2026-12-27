using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.GoogleDTOs
{
    public class GoogleLinkDTO
    {
        [Required, MaxLength(128)]
        public string Password { get; set; } = string.Empty;
    }
}
