using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.DTOs.MfaDTOs;

namespace ExcursionSaaS.Application.Interfaces.Authentication;

public interface IMfaService
{
    Task<MfaStatusDTO> GetStatusAsync(int userId);
    Task<MessageResponseDTO> SendSetupCodeAsync(int userId);
    Task<MfaSetupDTO> StartSetupAsync(int userId, MfaConfirmationDTO dto);
    Task<MfaSetupDTO> StartReplacementAsync(int userId, MfaConfirmationDTO dto);
    Task<MfaConfirmedDTO> ConfirmAppAsync(int userId, MfaCodeDTO dto);
    Task<RecoveryCodesDTO> CreateRecoveryCodesAsync(int userId, MfaConfirmationDTO dto);
    Task<MessageResponseDTO> DisableAsync(int userId, MfaConfirmationDTO dto);
}
