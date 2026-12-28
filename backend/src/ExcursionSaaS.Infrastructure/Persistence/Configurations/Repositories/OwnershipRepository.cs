using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations.Repositories
{
    public class OwnershipRepository : IOwnershipRepository
    {
        #region Constants and Constructor
        private const int MaxLockAttempts = 5;
        private const int AuditBatchSize = 1000;
        /// <summary>What replaces a personal value inside an audit entry, so it stays visible that something was there.</summary>
        private const string Removed = "[removed]";
        // The Username column of the audit log is shorter than an email address, and AuthService cuts what was typed.
        private const int AuditUsernameLength = 50;

        private readonly AppDbContext _appDbContext;

        public OwnershipRepository(AppDbContext appDbContext)
        {
            _appDbContext = appDbContext;
        }
        #endregion

        #region Locks
        public async Task<T> ExecuteWithLocksAsync<T>(Func<Task<RowLocks>> findRows, Func<Task<T>> action)
        {
            for (var attempt = 1; ; attempt++)
            {
                _appDbContext.ChangeTracker.Clear();
                var rows = await findRows();
                await using var transaction = await _appDbContext.Database.BeginTransactionAsync();
                try
                {
                    // The locks must stay the first statements: MySQL takes the snapshot for later reads only after they are granted.
                    foreach (var id in rows.OrganisationIds.Distinct().Order())
                        await _appDbContext.Database.ExecuteSqlAsync($"SELECT `Id` FROM `Organisation` WHERE `Id` = {id} FOR UPDATE");
                    foreach (var id in rows.UserIds.Distinct().Order())
                        await _appDbContext.Database.ExecuteSqlAsync($"SELECT `Id` FROM `User` WHERE `Id` = {id} FOR UPDATE");

                    var current = await findRows();
                    if (!current.OrganisationIds.Except(rows.OrganisationIds).Any() && !current.UserIds.Except(rows.UserIds).Any())
                    {
                        _appDbContext.ChangeTracker.Clear();
                        var result = await action();
                        await transaction.CommitAsync();
                        return result;
                    }
                    if (attempt == MaxLockAttempts)
                        throw new InvalidOperationException("Something else is changing the same data. Please try again.");
                }
                catch (Exception exception) when (attempt < MaxLockAttempts && IsDeadlock(exception))
                {
                    // MySQL has already rolled the transaction back.
                }
            }
        }

        private static bool IsDeadlock(Exception? exception) =>
            exception is MySqlException { ErrorCode: MySqlErrorCode.LockDeadlock }
            || (exception?.InnerException != null && IsDeadlock(exception.InnerException));

        public Task<List<int>> GetAffectedOrganisationIdsAsync(int userId) =>
            _appDbContext.Organisations
                .Where(o => o.OwnerId == userId
                    || _appDbContext.OwnershipOffers.Any(offer => offer.OrganisationId == o.Id && offer.CandidateId == userId && offer.Status == OwnershipOfferStatus.Pending))
                .Select(o => o.Id)
                .ToListAsync();

        public Task<List<int>> GetManagerIdsAsync(IReadOnlyCollection<int> organisationIds) =>
            _appDbContext.OrganisationMembers
                .Where(m => organisationIds.Contains(m.OrganisationId) && m.Role == OrganisationMemberRole.Manager)
                .Select(m => m.MemberId)
                .Distinct()
                .ToListAsync();

        public Task<List<int>> GetActiveAdminIdsAsync() =>
            _appDbContext.Users.Where(u => u.Role == Roles.Admin && u.DeactivatedAt == null).Select(u => u.Id).ToListAsync();
        #endregion

        #region Organisations and Members
        public Task<List<Organisation>> GetOwnedAsync(int ownerId) =>
            _appDbContext.Organisations.Include(o => o.Owner).Where(o => o.OwnerId == ownerId).OrderBy(o => o.Id).ToListAsync();

        public Task<List<MemberContact>> GetActiveMembersAsync(int organisationId) =>
            _appDbContext.OrganisationMembers
                .Where(m => m.OrganisationId == organisationId && m.Member.DeactivatedAt == null)
                .OrderBy(m => m.Id)
                .Select(m => new MemberContact(m.MemberId, m.Member.Name, m.Member.Email))
                .ToListAsync();

        public Task<User?> FindActiveMemberAsync(int organisationId, int userId) =>
            _appDbContext.OrganisationMembers
                .Where(m => m.OrganisationId == organisationId && m.MemberId == userId && m.Member.DeactivatedAt == null)
                .Select(m => m.Member)
                .FirstOrDefaultAsync();

        public async Task<User?> FindNextCandidateAsync(int organisationId, IReadOnlyList<OrganisationMemberRole> roles, DateTime since)
        {
            foreach (var role in roles)
            {
                var candidate = await Candidates(role, since)
                    .Where(m => m.OrganisationId == organisationId)
                    .OrderBy(m => m.JoinedAt)
                    .ThenBy(m => m.Id)
                    .Select(m => m.Member)
                    .FirstOrDefaultAsync();
                if (candidate != null)
                    return candidate;
            }
            return null;
        }

        private IQueryable<OrganisationMember> Candidates(OrganisationMemberRole role, DateTime since) =>
            _appDbContext.OrganisationMembers.Where(m => m.Role == role
                && m.Member.DeactivatedAt == null
                && m.MemberId != m.Organisation.OwnerId
                && !_appDbContext.OwnershipOffers.Any(offer =>
                    offer.OrganisationId == m.OrganisationId && offer.CandidateId == m.MemberId && offer.CreatedAt >= since));
        #endregion

        #region Offers
        public Task<OwnershipOffer?> FindOfferAsync(int offerId) =>
            _appDbContext.OwnershipOffers.Include(o => o.Candidate).Include(o => o.Organisation).FirstOrDefaultAsync(o => o.Id == offerId);

        public Task<OwnershipOffer?> FindPendingOfferAsync(int organisationId) =>
            _appDbContext.OwnershipOffers.Include(o => o.Candidate)
                .FirstOrDefaultAsync(o => o.OrganisationId == organisationId && o.Status == OwnershipOfferStatus.Pending);

        public Task<List<OwnershipOffer>> GetPendingOffersAsync(int candidateId) =>
            _appDbContext.OwnershipOffers.Include(o => o.Candidate).Include(o => o.Organisation)
                .Where(o => o.CandidateId == candidateId && o.Status == OwnershipOfferStatus.Pending)
                .OrderBy(o => o.ExpiresAt).ThenBy(o => o.Id)
                .ToListAsync();

        public Task<int> CountTransferOffersAsync(int organisationId, DateTime since) =>
            _appDbContext.OwnershipOffers.CountAsync(o => o.OrganisationId == organisationId && o.Kind == OwnershipOfferKind.Transfer && o.CreatedAt > since);

        public void Add(OwnershipOffer offer) => _appDbContext.OwnershipOffers.Add(offer);

        public Task SaveChangesAsync() => _appDbContext.SaveChangesAsync();
        #endregion

        #region Maintenance
        public Task<List<int>> FindOrganisationsToProcessAsync(DateTime now, IReadOnlyList<OrganisationMemberRole> roles) =>
            _appDbContext.Organisations
                .Where(o => (o.Owner.DeactivatedAt != null && o.Owner.DeletionDueAt > now)
                    || (o.Owner.DeactivatedAt == null && _appDbContext.OwnershipOffers.Any(offer => offer.OrganisationId == o.Id && offer.Status == OwnershipOfferStatus.Pending)))
                .Where(o => !_appDbContext.OwnershipOffers.Any(offer => offer.OrganisationId == o.Id
                    && offer.Status == OwnershipOfferStatus.Pending
                    && offer.ExpiresAt > now
                    && offer.Candidate.DeactivatedAt == null
                    && o.Members.Any(m => m.MemberId == offer.CandidateId && (offer.IsChosenByOwner || roles.Contains(m.Role)))))
                .OrderBy(o => o.Id)
                .Select(o => o.Id)
                .ToListAsync();

        public Task<List<int>> FindOffersToRemindAsync(DateTime now, DateTime expiresBefore) =>
            _appDbContext.OwnershipOffers
                .Where(o => o.Status == OwnershipOfferStatus.Pending && o.ReminderSentAt == null && o.ExpiresAt > now && o.ExpiresAt <= expiresBefore)
                .OrderBy(o => o.Id)
                .Select(o => o.Id)
                .ToListAsync();

        public async Task<bool> TryMarkRemindedAsync(int offerId, DateTime now) =>
            await _appDbContext.OwnershipOffers
                .Where(o => o.Id == offerId && o.Status == OwnershipOfferStatus.Pending && o.ReminderSentAt == null && o.ExpiresAt > now)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.ReminderSentAt, now)) == 1;

        public Task<List<int>> FindDueAccountIdsAsync(DateTime now) =>
            _appDbContext.Users.Where(u => u.DeletionDueAt <= now).OrderBy(u => u.DeletionDueAt).Select(u => u.Id).ToListAsync();

        public async Task<RowLocks> GetRowsForPermanentDeletionAsync(int userId)
        {
            var organisations = await _appDbContext.Organisations
                .Where(o => o.OwnerId == userId || o.Events.Any(e => e.OwnerId == userId))
                .Select(o => new { o.Id, o.OwnerId })
                .ToListAsync();
            return new RowLocks(organisations.Select(o => o.Id).ToList(), [userId, .. organisations.Select(o => o.OwnerId)]);
        }

        public async Task DeletePermanentlyAsync(User user)
        {
            // Nothing tracked may be saved later: the rows no longer exist.
            _appDbContext.ChangeTracker.Clear();

            await _appDbContext.Organisations.Where(o => o.OwnerId == user.Id).ExecuteDeleteAsync();
            // What is left belongs to organisations of other people.
            await _appDbContext.Database.ExecuteSqlAsync(
                $"UPDATE `Event` e JOIN `Organisation` o ON o.`Id` = e.`OrganisationId` SET e.`OwnerId` = o.`OwnerId` WHERE e.`OwnerId` = {user.Id}");
            // An unfinished registration with this address would keep the address, and block it.
            await _appDbContext.PendingUserRegistrations.Where(r => r.Email == user.Email).ExecuteDeleteAsync();
            await RemoveFromAuditLogAsync(user);
            // The database deletes the rest: memberships, notifications, offers, codes and MFA.
            await _appDbContext.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync();
        }

        public Task<bool> IsLogoUsedAsync(string url) => _appDbContext.Organisations.AnyAsync(o => o.OrganisationLogo == url);

        /// <summary>The action, the time and the identifiers stay. Entries about other people keep the data of those people.</summary>
        private async Task RemoveFromAuditLogAsync(User user)
        {
            var id = user.Id.ToString();
            var typedEmail = user.Email.Length > AuditUsernameLength ? user.Email[..AuditUsernameLength] : user.Email;

            // Read first and then updated by ID: an update that searches would lock entries that others are adding.
            var entryIds = await _appDbContext.AuditLogs
                .Where(a => a.UserId == user.Id
                    // Events of the account while nobody was signed in, such as registering and restoring.
                    || (a.UserId == null && a.EntityName == nameof(User) && a.EntityId == id)
                    // Failed logins that matched no account, for example with the email instead of the username.
                    || (a.UserId == null && a.Action == AuditAction.LoginFailed && (a.Username == user.Username || a.Username == typedEmail)))
                .Select(a => a.Id)
                .ToListAsync();
            foreach (var batch in entryIds.Chunk(AuditBatchSize))
                await _appDbContext.AuditLogs.Where(a => batch.Contains(a.Id)).ExecuteUpdateAsync(set => set
                    .SetProperty(a => a.Username, string.Empty)
                    .SetProperty(a => a.IpAddress, (string?)null));

            // Old and new values of the account itself.
            await _appDbContext.Database.ExecuteSqlAsync($"""
                UPDATE `AuditLog` SET
                    `OldValues` = JSON_REPLACE(`OldValues`, '$.Name', {Removed}, '$.Surname', {Removed}, '$.Username', {Removed}, '$.Email', {Removed}),
                    `NewValues` = JSON_REPLACE(`NewValues`, '$.Name', {Removed}, '$.Surname', {Removed}, '$.Username', {Removed}, '$.Email', {Removed})
                WHERE `EntityName` = 'User' AND `EntityId` = {id}
                """);

            // Role changes, which contain the username of the member.
            var roleEntryIds = await _appDbContext.Database.SqlQuery<int>($"""
                SELECT `Id` AS `Value` FROM `AuditLog`
                WHERE `EntityName` = 'Organisation' AND `Action` = {(int)AuditAction.OrganisationRoleChanged} AND JSON_EXTRACT(`NewValues`, '$.MemberId') = {user.Id}
                """).ToListAsync();
            foreach (var entryId in roleEntryIds)
                await _appDbContext.Database.ExecuteSqlAsync($"""
                    UPDATE `AuditLog` SET `OldValues` = JSON_REPLACE(`OldValues`, '$.Member', {Removed}), `NewValues` = JSON_REPLACE(`NewValues`, '$.Member', {Removed})
                    WHERE `Id` = {entryId}
                    """);
        }

        public async Task<int> DeleteAuditLogsBeforeAsync(DateTime limit, CancellationToken cancellationToken)
        {
            var total = 0;
            while (true)
            {
                var deleted = await _appDbContext.Database.ExecuteSqlAsync(
                    $"DELETE FROM `AuditLog` WHERE `Timestamp` < {limit} ORDER BY `Timestamp` LIMIT {AuditBatchSize}", cancellationToken);
                total += deleted;
                if (deleted < AuditBatchSize)
                    return total;
            }
        }
        #endregion
    }
}
