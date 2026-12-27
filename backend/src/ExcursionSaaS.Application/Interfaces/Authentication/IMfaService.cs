using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.DTOs.MfaDTOs;
using ExcursionSaaS.Application.Interfaces.Security;

namespace ExcursionSaaS.Application.Interfaces.Authentication;

public interface IMfaService
{
    Task<MfaStatusDTO> GetStatusAsync(int userId);
    Task<MessageResponseDTO> SendSetupCodeAsync(int userId);
    Task<MfaSetupDTO> StartSetupAsync(int userId, IdentityConfirmation confirmation);
    Task<MfaSetupDTO> StartReplacementAsync(int userId, IdentityConfirmation confirmation);
    Task<MfaConfirmedDTO> ConfirmAppAsync(int userId, MfaCodeDTO dto);
    Task<RecoveryCodesDTO> CreateRecoveryCodesAsync(int userId, IdentityConfirmation confirmation);
    Task<MessageResponseDTO> DisableAsync(int userId, IdentityConfirmation confirmation);
}
