using ExcursionSaaS.Application.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations.Repositories
{
    public class PasswordAttemptRepository : IPasswordAttemptRepository
    {
        #region Constructor
        private readonly AppDbContext _appDbContext;

        public PasswordAttemptRepository(AppDbContext appDbContext)
        {
            _appDbContext = appDbContext;
        }
        #endregion

        #region Repository Operations
        public async Task<bool> TryReserveAttemptAsync(int userId, int maxAttempts, TimeSpan period)
        {
            var now = DateTime.UtcNow;
            var periodStart = now - period;
            await _appDbContext.Database.ExecuteSqlAsync(
                $"INSERT IGNORE INTO `UserPasswordAttempt` (`UserId`, `FailedAttempts`, `LastAttemptAt`) VALUES ({userId}, 0, {now})");

            // Restarting the count also sets the time, so of two simultaneous requests only one can do it.
            var restarted = await _appDbContext.UserPasswordAttempts
                .Where(a => a.UserId == userId && a.LastAttemptAt <= periodStart)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(a => a.FailedAttempts, 1)
                    .SetProperty(a => a.LastAttemptAt, now));
            if (restarted == 1)
                return true;

            return await _appDbContext.UserPasswordAttempts
                .Where(a => a.UserId == userId && a.FailedAttempts < maxAttempts)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(a => a.FailedAttempts, a => a.FailedAttempts + 1)
                    .SetProperty(a => a.LastAttemptAt, now)) == 1;
        }

        public Task ReleaseAttemptAsync(int userId) =>
            _appDbContext.UserPasswordAttempts
                .Where(a => a.UserId == userId && a.FailedAttempts > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.FailedAttempts, a => a.FailedAttempts - 1));

        public Task ClearAsync(int userId) =>
            _appDbContext.UserPasswordAttempts.Where(a => a.UserId == userId).ExecuteDeleteAsync();
        #endregion
    }
}
