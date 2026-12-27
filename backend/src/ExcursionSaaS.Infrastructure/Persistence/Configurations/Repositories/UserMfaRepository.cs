using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations.Repositories
{
    public class UserMfaRepository : IUserMfaRepository
    {
        #region Constructor
        private readonly AppDbContext _appDbContext;

        public UserMfaRepository(AppDbContext appDbContext)
        {
            _appDbContext = appDbContext;
        }
        #endregion

        #region Queries
        public Task<UserMfa?> FindAsync(int userId) => _appDbContext.UserMfas.FirstOrDefaultAsync(m => m.UserId == userId);

        public Task<List<MfaRecoveryCode>> GetRecoveryCodesAsync(int userId) =>
            _appDbContext.MfaRecoveryCodes.Where(c => c.UserId == userId).ToListAsync();

        public Task<int> CountRecoveryCodesAsync(int userId) =>
            _appDbContext.MfaRecoveryCodes.CountAsync(c => c.UserId == userId);

        public Task<List<int>> FindUsersWithoutMfaAsync(IReadOnlyCollection<int> userIds) =>
            _appDbContext.Users.Where(u => userIds.Contains(u.Id) && u.MfaEnabledAt == null).Select(u => u.Id).ToListAsync();
        #endregion

        #region Changes
        public Task AddAsync(UserMfa mfa) => _appDbContext.UserMfas.AddAsync(mfa).AsTask();

        public void Remove(UserMfa mfa) => _appDbContext.UserMfas.Remove(mfa);

        public void RemoveRecoveryCodes(IEnumerable<MfaRecoveryCode> codes) => _appDbContext.MfaRecoveryCodes.RemoveRange(codes);

        public Task AddRecoveryCodesAsync(IEnumerable<MfaRecoveryCode> codes) => _appDbContext.MfaRecoveryCodes.AddRangeAsync(codes);

        public async Task<bool> TrySaveChangesAsync()
        {
            try
            {
                await _appDbContext.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                return false;
            }
        }
        #endregion

        #region Single-Statement Checks
        public async Task<bool> TryReserveAttemptAsync(int userId, int maxAttempts, TimeSpan period)
        {
            var now = DateTime.UtcNow;
            var periodStart = now - period;

            // Restarting the count also sets the time, so of two simultaneous requests only one can do it.
            var restarted = await _appDbContext.UserMfas
                .Where(m => m.UserId == userId && (m.LastAttemptAt == null || m.LastAttemptAt <= periodStart))
                .ExecuteUpdateAsync(set => set
                    .SetProperty(m => m.FailedAttempts, 1)
                    .SetProperty(m => m.LastAttemptAt, now));
            if (restarted == 1)
                return true;

            return await _appDbContext.UserMfas
                .Where(m => m.UserId == userId && m.FailedAttempts < maxAttempts)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(m => m.FailedAttempts, m => m.FailedAttempts + 1)
                    .SetProperty(m => m.LastAttemptAt, now)) == 1;
        }

        public Task ReleaseAttemptAsync(int userId) =>
            _appDbContext.UserMfas
                .Where(m => m.UserId == userId && m.FailedAttempts > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.FailedAttempts, m => m.FailedAttempts - 1));

        public async Task<bool> TryUseStepAsync(int userId, byte[] secret, long step) =>
            await _appDbContext.UserMfas
                .Where(m => m.UserId == userId && m.Secret == secret && m.LastUsedStep < step)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.LastUsedStep, step)) == 1;

        public async Task<bool> TryUseRecoveryCodeAsync(int userId, string codeHash) =>
            await _appDbContext.MfaRecoveryCodes
                .Where(c => c.UserId == userId && c.CodeHash == codeHash)
                .ExecuteDeleteAsync() == 1;

        public async Task<bool> TryUsePendingAttemptAsync(int userId, byte[] pendingSecret, int maxAttempts) =>
            await _appDbContext.UserMfas
                .Where(m => m.UserId == userId && m.PendingSecret == pendingSecret && m.PendingAttempts < maxAttempts)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.PendingAttempts, m => m.PendingAttempts + 1)) == 1;
        #endregion
    }
}
