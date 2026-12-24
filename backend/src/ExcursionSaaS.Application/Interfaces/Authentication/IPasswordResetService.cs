using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;

namespace ExcursionSaaS.Application.Interfaces.Authentication;

public interface IPasswordResetService
{
    Task<MessageResponseDTO> RequestAsync(ForgotPasswordDTO dto);
    Task<MessageResponseDTO> ResetAsync(ResetPasswordDTO dto);
}
