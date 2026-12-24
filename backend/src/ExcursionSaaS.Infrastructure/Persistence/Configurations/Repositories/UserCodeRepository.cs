using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations.Repositories
{
    public class UserCodeRepository : IUserCodeRepository
    {
        #region Constructor
        private readonly AppDbContext _appDbContext;

        public UserCodeRepository(AppDbContext appDbContext)
        {
            _appDbContext = appDbContext;
        }
        #endregion

        #region Repository Operations
        public Task<UserCode?> FindAsync(int userId, UserCodePurpose purpose) =>
            _appDbContext.UserCodes.FirstOrDefaultAsync(c => c.UserId == userId && c.Purpose == purpose);

        public Task AddAsync(UserCode code) => _appDbContext.UserCodes.AddAsync(code).AsTask();

        public async Task<bool> TryUseAttemptAsync(int codeId, int maxAttempts) =>
            await _appDbContext.UserCodes
                .Where(c => c.Id == codeId && c.Attempts < maxAttempts)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.Attempts, c => c.Attempts + 1)) == 1;

        public async Task<bool> TryConsumeAsync(int codeId, string codeHash) =>
            await _appDbContext.UserCodes
                .Where(c => c.Id == codeId && c.CodeHash == codeHash)
                .ExecuteDeleteAsync() == 1;
        #endregion
    }
}
