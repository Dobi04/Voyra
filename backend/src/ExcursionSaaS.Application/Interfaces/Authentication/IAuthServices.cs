using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;

namespace ExcursionSaaS.Application.Interfaces.Authentication;

public interface IAuthServices
{
    #region Authentication Operations
    Task<MessageResponseDTO> RegisterAsync(RegistrationDTO dto);
    Task<AuthResponseDTO> LoginAsync(LogInDTO dto);
    Task<AuthResponseDTO> LoginWithMfaAsync(string? mfaToken, string code);
    Task<AuthResponseDTO> VerifyEmailAsync(VerifyEmailDto dto);
    Task<MessageResponseDTO> ResendVerificationCodeAsync(ResendVerificationCodeDTO dto);
    #endregion
}
