using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Interfaces.Accounts;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Organisations;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Storage;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;

namespace ExcursionSaaS.Application.Services;

public class AccountMaintenanceService : IAccountMaintenanceService
{
    #region Constructor
    private readonly IOwnershipRepository _repository;
    private readonly IOrganisationRepository _organisationRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUserMfaRepository _mfaRepository;
    private readonly IOwnershipTransferProcess _process;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ILogoStorage _logoStorage;
    private readonly IEmailQueue _emailQueue;
    private readonly IAppLinks _links;
    private readonly TimeProvider _time;

    public AccountMaintenanceService(
        IOwnershipRepository repository,
        IOrganisationRepository organisationRepository,
        IUserRepository userRepository,
        IUserMfaRepository mfaRepository,
        IOwnershipTransferProcess process,
        IAuditLogRepository auditLogRepository,
        ILogoStorage logoStorage,
        IEmailQueue emailQueue,
        IAppLinks links,
        TimeProvider time)
    {
        _repository = repository;
        _organisationRepository = organisationRepository;
        _userRepository = userRepository;
        _mfaRepository = mfaRepository;
        _process = process;
        _auditLogRepository = auditLogRepository;
        _logoStorage = logoStorage;
        _emailQueue = emailQueue;
        _links = links;
        _time = time;
    }
    #endregion

    #region Offers
    public Task<List<int>> FindOrganisationsAsync() => _repository.FindOrganisationsToProcessAsync(_time.Now(), OrganisationRolePolicy.SuccessorRoles);

    public async Task ProcessOrganisationAsync(int organisationId)
    {
        var emails = await _repository.ExecuteWithLocksAsync(
            async () => new RowLocks([organisationId], await _repository.GetManagerIdsAsync([organisationId])),
            async () =>
            {
                List<QueuedEmail> collected = [];
                var organisation = await _organisationRepository.GetOrganisationByIdAsync(organisationId);
                var now = _time.Now();
                if (organisation == null || !OrganisationSuspension.IsSuspended(organisation))
                    return collected;

                var offer = await _repository.FindPendingOfferAsync(organisationId);
                if (offer == null)
                    // For example a Manager who has restored their account since the last candidate declined.
                    await _process.TryOfferNextAsync(organisation, collected);
                else if (offer.ExpiresAt <= now)
                    await _process.CloseAndContinueAsync(offer, organisation, OwnershipOfferStatus.Expired, AuditActor.System, collected);
                else if (!OwnershipTransferProcess.CanTakeOver(offer, organisation, offer.Candidate))
                    await _process.CloseAndContinueAsync(offer, organisation, OwnershipOfferStatus.Cancelled, AuditActor.System, collected);
                return collected;
            });
        emails.ForEach(_emailQueue.Enqueue);
    }

    public Task<List<int>> FindRemindersAsync() =>
        _repository.FindOffersToRemindAsync(_time.Now(), expiresBefore: _time.Now() + AccountDeletionPolicy.ReminderBeforeExpiry);

    public async Task SendReminderAsync(int offerId)
    {
        // Marked before sending: one lost reminder is better than the same one from every instance.
        if (!await _repository.TryMarkRemindedAsync(offerId, _time.Now()) || await _repository.FindOfferAsync(offerId) is not { } offer)
            return;

        _emailQueue.Enqueue(new QueuedEmail(offer.Candidate.Email, OwnershipOfferEmail.Subject(isReminder: true), OwnershipOfferEmail.BuildHtml(
            isReminder: true, offer.Candidate.Name, offer.Organisation.OrganisationName, offer.ExpiresAt, !OrganisationRolePolicy.CanBecomeOwner(offer.Candidate), _links.To(OwnershipOfferEmail.Page))));
    }
    #endregion

    #region MFA Reminders
    public Task<List<int>> FindMfaRemindersAsync() =>
        _mfaRepository.FindUsersToRemindAsync(OrganisationRolePolicy.RolesRemindedAboutMfa, _time.Now() - MfaPolicy.ReminderInterval, MfaPolicy.RemindersPerRun);

    public async Task SendMfaReminderAsync(int userId)
    {
        var now = _time.Now();
        // Marked before sending: one lost reminder is better than the same one from every instance.
        if (!await _mfaRepository.TryMarkRemindedAsync(userId, OrganisationRolePolicy.RolesRemindedAboutMfa, now - MfaPolicy.ReminderInterval, now)
            || await _userRepository.FindByIdAsync(userId) is not { } user)
            return;

        // The only place where someone is reminded, so other ways, such as the notifications of issue 57, belong here too.
        _emailQueue.Enqueue(new QueuedEmail(user.Email, MfaReminderEmail.Subject, MfaReminderEmail.BuildHtml(user.Name, _links.To(MfaReminderEmail.Page))));
    }
    #endregion

    #region Permanent Deletion
    public Task<List<int>> FindDueAccountsAsync() => _repository.FindDueAccountIdsAsync(_time.Now());

    public async Task<bool> DeletePermanentlyAsync(int userId)
    {
        var logos = await _repository.ExecuteWithLocksAsync(
            () => _repository.GetRowsForPermanentDeletionAsync(userId),
            () => DeleteAccountAsync(userId));
        if (logos == null)
            return false;

        // Files cannot be rolled back, so they go only after the commit. Any organisation can use the URL of another one's logo.
        foreach (var logo in logos)
            if (!await _repository.IsLogoUsedAsync(logo))
                _logoStorage.Delete(logo);
        return true;
    }

    /// <summary>Returns the logos of the deleted organisations, or null if the account must stay.</summary>
    private async Task<List<string>?> DeleteAccountAsync(int userId)
    {
        var now = _time.Now();
        if (await _userRepository.FindByIdAsync(userId) is not { DeactivatedAt: not null } user || !AccountDeletionPolicy.IsPastDue(user, now))
            return null;

        var organisations = await _repository.GetOwnedAsync(userId);
        await _repository.DeletePermanentlyAsync(user);

        foreach (var organisation in organisations)
            await _auditLogRepository.AddAsync(AuditActor.System.Entry(nameof(Organisation), organisation.Id, AuditAction.Delete, now, new { DeletedWithOwnerId = userId }));
        await _auditLogRepository.AddAsync(AuditActor.System.Entry(nameof(User), userId, AuditAction.AccountDeleted, now));
        await _auditLogRepository.SaveChangesAsync();
        return organisations.Select(o => o.OrganisationLogo).Where(logo => !string.IsNullOrEmpty(logo)).Distinct().ToList();
    }

    public Task<int> DeleteOldAuditLogsAsync(CancellationToken cancellationToken) =>
        _repository.DeleteAuditLogsBeforeAsync(_time.Now().AddMonths(-AccountDeletionPolicy.AuditLogMonths), cancellationToken);
    #endregion
}
