namespace ExcursionSaaS.Application.Interfaces.Repositories;

public interface IPasswordAttemptRepository
{
    /// <summary>
    /// Counts an attempt before the password is checked, so simultaneous requests cannot exceed the limit. The count
    /// restarts after a period without attempts.
    /// </summary>
    Task<bool> TryReserveAttemptAsync(int userId, int maxAttempts, TimeSpan period);

    /// <summary>Takes back the attempt of a correct password. Earlier wrong ones still count.</summary>
    Task ReleaseAttemptAsync(int userId);

    /// <summary>Forgets all attempts. For a new password, which the earlier ones were not guessing.</summary>
    Task ClearAsync(int userId);
}
