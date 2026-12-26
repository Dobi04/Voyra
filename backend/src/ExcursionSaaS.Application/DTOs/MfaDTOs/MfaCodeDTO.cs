using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.MfaDTOs
{
    public class MfaCodeDTO
    {
        [Required, StringLength(40)]
        public string Code { get; set; } = string.Empty;
    }
}
