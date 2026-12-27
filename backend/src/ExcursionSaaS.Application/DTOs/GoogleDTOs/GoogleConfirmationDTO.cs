using ExcursionSaaS.Domain.Enums.Users;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace ExcursionSaaS.Application.DTOs.GoogleDTOs
{
    public class GoogleConfirmationDTO
    {
        [Required, EnumDataType(typeof(IdentityAction)), JsonConverter(typeof(JsonStringEnumConverter))]
        public IdentityAction? Action { get; set; }
    }
}
