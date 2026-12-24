using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Interfaces.Repositories;

public interface IUserCodeRepository
{
    Task<UserCode?> FindAsync(int userId, UserCodePurpose purpose);
    Task AddAsync(UserCode code);

    /// <summary>Counts an attempt before the code is checked, so simultaneous requests cannot exceed the limit.</summary>
    Task<bool> TryUseAttemptAsync(int codeId, int maxAttempts);

    /// <summary>Deletes the code. Returns false when another request has already used or replaced it.</summary>
    Task<bool> TryConsumeAsync(int codeId, string codeHash);
}
