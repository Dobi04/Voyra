using ExcursionSaaS.Application.DTOs.AdminDTOs;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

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

        public async Task<SaveResult> TrySaveChangesAsync()
        {
            try
            {
                await _appDbContext.SaveChangesAsync();
                return SaveResult.Saved;
            }
            catch (DbUpdateConcurrencyException)
            {
                return SaveResult.Changed;
            }
            catch (DbUpdateException exception) when (exception.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry } duplicate)
            {
                // The message contains the refused value too, but always ends with the name of the index.
                bool IsIndex(string property) => duplicate.Message.EndsWith($"IX_User_{property}'", StringComparison.Ordinal);
                return IsIndex(nameof(User.Username)) ? SaveResult.UsernameTaken
                    : IsIndex(nameof(User.Email)) ? SaveResult.EmailTaken
                    : IsIndex(nameof(User.GoogleSubject)) ? SaveResult.GoogleAccountTaken
                    : SaveResult.Changed;
            }
        }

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

        public async Task<User?> FindByGoogleSubjectAsync(string subject) => await _appDbContext.Users.FirstOrDefaultAsync(u => u.GoogleSubject == subject);

        public Task<int?> GetSessionVersionAsync(int id) => _appDbContext.Users
            .Where(u => u.Id == id)
            .Select(u => (int?)u.SessionVersion)
            .FirstOrDefaultAsync();

        public Task<ActiveSession?> FindActiveSessionAsync(int id, IReadOnlyCollection<OrganisationMemberRole> blockingRoles)
        {
            // Organisation.OwnerId decides who the owner is, as everywhere else. The membership only repeats it.
            var ownersAreBlocked = blockingRoles.Contains(OrganisationMemberRole.Owner);
            return _appDbContext.Users
                .Where(u => u.Id == id && u.DeactivatedAt == null)
                .Select(u => new ActiveSession(u.SessionVersion, u.Role, u.MfaEnabledAt != null,
                    (ownersAreBlocked && _appDbContext.Organisations.Any(o => o.OwnerId == u.Id))
                        || _appDbContext.OrganisationMembers.Any(m => m.MemberId == u.Id && blockingRoles.Contains(m.Role))))
                .FirstOrDefaultAsync();
        }

        public Task<int> CountAuditedAsync(int userId, AuditAction action, DateTime since) =>
            _appDbContext.AuditLogs.CountAsync(a => a.UserId == userId && a.Action == action && a.Timestamp > since);

        public async Task<(List<AccountWithoutMfaDTO> Items, int TotalCount)> GetWithoutMfaAsync(IReadOnlyCollection<Roles> exemptRoles, int page, int pageSize)
        {
            var query = _appDbContext.Users.Where(u => u.MfaEnabledAt == null && u.DeactivatedAt == null && !exemptRoles.Contains(u.Role));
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
