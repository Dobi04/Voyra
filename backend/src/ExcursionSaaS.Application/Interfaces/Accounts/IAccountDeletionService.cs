using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Application.DTOs.AccountDTOs;
using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;

namespace ExcursionSaaS.Application.Interfaces.Accounts;

/// <summary>Deleting the signed-in user's account. It can be restored until the date in the answer.</summary>
public interface IAccountDeletionService
{
    /// <summary>What would happen now: the date, and who would get each organisation.</summary>
    Task<AccountDeletionPreviewDTO> GetPreviewAsync(int userId);

    Task<MessageResponseDTO> SendCodeAsync(int userId);

    /// <summary>Deactivates the account and starts the transfer of its organisations, both or neither.</summary>
    /// <exception cref="Exceptions.AccountDeletionConflictException">Something changed since the user made the choices.</exception>
    Task<AccountDeletedDTO> DeleteAsync(int userId, DeleteAccountDTO dto, string? googleProof);
}

/// <summary>Restoring a deleted account, after a correct login that did not create a session.</summary>
public interface IAccountRestoreService
{
    /// <summary>Proof that the login was correct. It works only here, for a few minutes and until the account changes.</summary>
    string CreateToken(User user);

    /// <exception cref="UnauthorizedAccessException">The proof is missing, expired or already used.</exception>
    Task<AccountRestoreDTO> GetAsync(string? token);

    /// <inheritdoc cref="GetAsync"/>
    Task<AuthResponseDTO> RestoreAsync(string? token);
}

/// <summary>The work of the maintenance job, in pieces that can fail separately. Each one checks everything again, so repeating it is safe.</summary>
public interface IAccountMaintenanceService
{
    Task<List<int>> FindOrganisationsAsync();
    /// <summary>Closes an offer that has ended, and offers the organisation to the next candidate.</summary>
    Task ProcessOrganisationAsync(int organisationId);
    Task<List<int>> FindRemindersAsync();
    Task SendReminderAsync(int offerId);
    /// <summary>Users whose role waits for MFA, when it is time to remind them.</summary>
    Task<List<int>> FindMfaRemindersAsync();
    Task SendMfaReminderAsync(int userId);
    Task<List<int>> FindDueAccountsAsync();
    /// <summary>Deletes the account permanently. Does nothing when it was restored in the meantime.</summary>
    Task<bool> DeletePermanentlyAsync(int userId);
    Task<int> DeleteOldAuditLogsAsync(CancellationToken cancellationToken);
}
