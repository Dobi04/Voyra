using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Interfaces.Repositories;

/// <summary>The Try methods run as one database statement each, so simultaneous requests cannot both succeed.</summary>
public interface IUserMfaRepository
{
    #region Query Methods
    Task<UserMfa?> FindAsync(int userId);
    Task<List<MfaRecoveryCode>> GetRecoveryCodesAsync(int userId);
    Task<int> CountRecoveryCodesAsync(int userId);

    /// <summary>Which of these users have MFA turned off right now.</summary>
    Task<List<int>> FindUsersWithoutMfaAsync(IReadOnlyCollection<int> userIds);
    #endregion

    #region Command Methods
    Task AddAsync(UserMfa mfa);
    void Remove(UserMfa mfa);
    void RemoveRecoveryCodes(IEnumerable<MfaRecoveryCode> codes);
    Task AddRecoveryCodesAsync(IEnumerable<MfaRecoveryCode> codes);

    /// <summary>Counts an attempt before the code is checked. The count restarts after a period without attempts.</summary>
    Task<bool> TryReserveAttemptAsync(int userId, int maxAttempts, TimeSpan period);

    /// <summary>Takes back the attempt of a correct code. Earlier wrong ones still count.</summary>
    Task ReleaseAttemptAsync(int userId);

    /// <summary>Accepts a code only if no code of the same or a later step was used, and the app was not replaced.</summary>
    Task<bool> TryUseStepAsync(int userId, byte[] secret, long step);

    Task<bool> TryUseRecoveryCodeAsync(int userId, string codeHash);

    /// <summary>Counts an attempt to confirm a new app.</summary>
    Task<bool> TryUsePendingAttemptAsync(int userId, byte[] pendingSecret, int maxAttempts);

    /// <summary>Saves everything in one transaction. Returns false when another request changed the setup first.</summary>
    Task<bool> TrySaveChangesAsync();
    #endregion
}
