using ExcursionSaaS.Application.DTOs.AdminDTOs;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations.Repositories
{
    public class UserRepository : IUserRepository
    {
        #region Constructor
        private readonly AppDbContext _appDbContext;

        public UserRepository(AppDbContext appDbContext)
        {
            _appDbContext = appDbContext;
        }
        #endregion

        #region Repository Operations
        public Task Add(User user) => _appDbContext.Users.AddAsync(user).AsTask();

        public async Task<User?> FindByEmailAsync(string email) => await _appDbContext.Users.FirstOrDefaultAsync(u => u.Email == email);

        public async Task<User?> FindByUsernameAsync(string username) => await _appDbContext.Users.FirstOrDefaultAsync(u => u.Username == username);

        public async Task<PendingUserRegistration?> FindPendingByEmailAsync(string email) => await _appDbContext.PendingUserRegistrations.FirstOrDefaultAsync(r => r.Email == email);

        public async Task<PendingUserRegistration?> FindPendingByUsernameAsync(string username) => await _appDbContext.PendingUserRegistrations.FirstOrDefaultAsync(r => r.Username == username);

        public Task AddPendingAsync(PendingUserRegistration registration) => _appDbContext.PendingUserRegistrations.AddAsync(registration).AsTask();

        public Task RemovePendingAsync(PendingUserRegistration registration)
        {
            _appDbContext.PendingUserRegistrations.Remove(registration);
            return Task.CompletedTask;
        }

        public async Task SaveChangesAsync() => await _appDbContext.SaveChangesAsync();

        public async Task SaveAndRevokeSessionsAsync(User user)
        {
            while (true)
            {
                try
                {
                    await _appDbContext.SaveChangesAsync();
                    return;
                }
                catch (DbUpdateConcurrencyException)
                {
                    // Without a stored version, the account was deleted and trying again would never succeed.
                    if (await GetSessionVersionAsync(user.Id) is not { } storedVersion)
                        throw;

                    _appDbContext.Entry(user).Property(u => u.SessionVersion).OriginalValue = storedVersion;
                    user.SessionVersion = storedVersion + 1;
                }
            }
        }

        public async Task<User?> FindByIdAsync(int id) => await _appDbContext.Users.FirstOrDefaultAsync(u => u.Id == id);

        public Task<int?> GetSessionVersionAsync(int id) => _appDbContext.Users
            .Where(u => u.Id == id)
            .Select(u => (int?)u.SessionVersion)
            .FirstOrDefaultAsync();

        public async Task<(List<AccountWithoutMfaDTO> Items, int TotalCount)> GetWithoutMfaAsync(IReadOnlyCollection<Roles> exemptRoles, int page, int pageSize)
        {
            var query = _appDbContext.Users.Where(u => u.MfaEnabledAt == null && !exemptRoles.Contains(u.Role));
            var totalCount = await query.CountAsync();
            var items = await query
                .OrderBy(u => u.Username)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(u => new AccountWithoutMfaDTO
                {
                    Id = u.Id,
                    Username = u.Username,
                    Name = u.Name,
                    Surname = u.Surname,
                    Email = u.Email,
                    Role = u.Role.ToString()
                })
                .ToListAsync();

            return (items, totalCount);
        }
        #endregion
    }
}
