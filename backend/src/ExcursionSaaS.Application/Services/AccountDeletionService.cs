using ExcursionSaaS.Application.DTOs.AccountDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Accounts;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Organisations;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Services;

public class AccountDeletionService : IAccountDeletionService
{
    #region Constants and Constructor
    public const string LastAdministratorMessage =
        "You are the only administrator, so your account cannot be deleted. Someone else must become an administrator first.";
    public const string ChangedMessage = "Your organisations or their members have just changed. Check what will happen to them and confirm again.";
    public const string WrongConfirmationMessage = "The password or code is wrong, or the code has expired or was already used.";
    public const string WrongGoogleConfirmationMessage = "The code is wrong or was already used, or the Google confirmation is no longer valid.";
    public const string LimitMessage = "You have deleted your account several times in the last hour. Please try again later.";

    private readonly IUserRepository _userRepository;
    private readonly IOwnershipRepository _ownershipRepository;
    private readonly IOrganisationRepository _organisationRepository;
    private readonly IOwnershipTransferProcess _process;
    private readonly IIdentityConfirmationService _confirmationService;
    private readonly IUserCodeService _codeService;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IEmailQueue _emailQueue;
    private readonly IAppLinks _links;
    private readonly TimeProvider _time;

    public AccountDeletionService(
        IUserRepository userRepository,
        IOwnershipRepository ownershipRepository,
        IOrganisationRepository organisationRepository,
        IOwnershipTransferProcess process,
        IIdentityConfirmationService confirmationService,
        IUserCodeService codeService,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService,
        IEmailQueue emailQueue,
        IAppLinks links,
        TimeProvider time)
    {
        _userRepository = userRepository;
        _ownershipRepository = ownershipRepository;
        _organisationRepository = organisationRepository;
        _process = process;
        _confirmationService = confirmationService;
        _codeService = codeService;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
        _emailQueue = emailQueue;
        _links = links;
        _time = time;
    }
    #endregion

    #region Preview and Code
    public async Task<AccountDeletionPreviewDTO> GetPreviewAsync(int userId)
    {
        var user = await FindUserAsync(userId);
        var preview = new AccountDeletionPreviewDTO
        {
            DeletionDate = _time.Now() + AccountDeletionPolicy.RestorePeriod,
            IsLastAdministrator = await IsLastAdministratorAsync(user),
            HasPassword = user.PasswordHash != null,
            HasMfa = user.MfaEnabledAt != null
        };
        foreach (var organisation in await _ownershipRepository.GetOwnedAsync(userId))
        {
            preview.Organisations.Add(new OrganisationToTransferDTO
            {
                OrganisationId = organisation.Id,
                OrganisationName = organisation.OrganisationName,
                OtherMembersCount = (await _ownershipRepository.GetActiveMembersAsync(organisation.Id)).Count(m => m.UserId != userId),
                FirstCandidate = (await FindFirstManagerAsync(organisation.Id))?.Username
            });
        }
        return preview;
    }

    public async Task<MessageResponseDTO> SendCodeAsync(int userId)
    {
        var user = await FindUserAsync(userId);
        if (user.MfaEnabledAt != null)
            throw new InvalidOperationException("Use a code from your authenticator app, or a recovery code.");
        if (user.PasswordHash == null)
            throw new InvalidOperationException("This account has no password. Confirm your identity with Google.");

        var code = await _codeService.IssueAsync(user, UserCodePurpose.AccountDelete)
            ?? throw new TooManyAttemptsException(UserCodeService.LimitMessage);
        _emailQueue.Enqueue(new QueuedEmail(user.Email, AccountDeletionCodeEmail.Subject,
            AccountDeletionCodeEmail.BuildHtml(user.Name, code, UserCodeService.CodeValidityMinutes)));
        return new MessageResponseDTO { Message = "We have sent a code to your email address." };
    }
    #endregion

    #region Deletion
    public async Task<AccountDeletedDTO> DeleteAsync(int userId, DeleteAccountDTO dto, string? googleProof)
    {
        var user = await FindUserAsync(userId);
        var confirmedVersion = user.SessionVersion;

        // Checked first without a lock, so that a refused request does not use up the code or the Google confirmation.
        await EnsureAllowedAsync(user, dto);
        // Before the transaction, so that rolling it back cannot erase a counted attempt or give a used code back.
        if (!await _confirmationService.ConfirmAsync(user, IdentityAction.AccountDelete, new IdentityConfirmation(dto.Password, dto.Code, googleProof)))
            throw new InvalidOperationException(user.PasswordHash != null ? WrongConfirmationMessage : WrongGoogleConfirmationMessage);

        var isAdministrator = user.Role == Roles.Admin;
        var (dueAt, emails) = await _ownershipRepository.ExecuteWithLocksAsync(
            () => FindRowsAsync(userId, isAdministrator, dto),
            () => DeactivateAsync(userId, confirmedVersion, dto));
        emails.ForEach(_emailQueue.Enqueue);
        return new AccountDeletedDTO { DeletionDate = dueAt };
    }

    private async Task<RowLocks> FindRowsAsync(int userId, bool isAdministrator, DeleteAccountDTO dto)
    {
        var organisationIds = await _ownershipRepository.GetAffectedOrganisationIdsAsync(userId);
        List<int> userIds = [userId, .. await _ownershipRepository.GetManagerIdsAsync(organisationIds), .. dto.Organisations.Select(o => o.SuccessorId).OfType<int>()];
        // Two administrators who delete their accounts at the same moment must see each other.
        if (isAdministrator)
            userIds.AddRange(await _ownershipRepository.GetActiveAdminIdsAsync());
        return new RowLocks(organisationIds, userIds);
    }

    private async Task<(DateTime DueAt, List<QueuedEmail> Emails)> DeactivateAsync(int userId, int confirmedVersion, DeleteAccountDTO dto)
    {
        var user = await FindUserAsync(userId);
        if (user.DeactivatedAt != null || user.SessionVersion != confirmedVersion)
            throw new AccountDeletionConflictException("Your account has just changed. Reload the page and try again.");
        await EnsureAllowedAsync(user, dto);

        var now = _time.Now();
        var dueAt = now + AccountDeletionPolicy.RestorePeriod;
        // The first one: emails to the members of a large organisation can fill the queue, which then drops the rest.
        List<QueuedEmail> emails = [new(user.Email, AccountDeletionScheduledEmail.Subject,
            AccountDeletionScheduledEmail.BuildHtml(user.Name, dueAt, _links.To("/")))];
        var actor = AuditActor.From(user, _currentUserService);

        user.DeactivatedAt = now;
        user.DeletionDueAt = dueAt;
        user.SessionVersion++; // Signs the user out everywhere.
        await _auditLogRepository.AddAsync(actor.Entry(nameof(User), userId, AuditAction.AccountDeletionRequested, now, new { DeletionDueAt = dueAt }));
        await _userRepository.SaveChangesAsync();

        foreach (var organisation in await _ownershipRepository.GetOwnedAsync(userId))
            await _process.StartAsync(organisation, dto.Organisations.First(o => o.OrganisationId == organisation.Id).SuccessorId, actor, emails);

        // Offers that this user has for organisations of other people go to the next candidates.
        foreach (var offer in await _ownershipRepository.GetPendingOffersAsync(userId))
        {
            var organisation = (await _organisationRepository.GetOrganisationByIdAsync(offer.OrganisationId))!;
            await _process.CloseAndContinueAsync(offer, organisation, OwnershipOfferStatus.Cancelled, actor, emails);
        }

        return (dueAt, emails);
    }
    #endregion

    #region Checks
    private async Task EnsureAllowedAsync(User user, DeleteAccountDTO dto)
    {
        if (await IsLastAdministratorAsync(user))
            throw new AccountDeletionConflictException(LastAdministratorMessage);
        if (await _userRepository.CountAuditedAsync(user.Id, AuditAction.AccountDeletionRequested, since: _time.Now().AddHours(-1)) >= AccountDeletionPolicy.MaxDeletionsPerHour)
            throw new TooManyAttemptsException(LimitMessage);

        if (dto.Organisations.Contains(null!))
            throw new AccountDeletionConflictException(ChangedMessage);
        var owned = await _ownershipRepository.GetOwnedAsync(user.Id);
        var choices = dto.Organisations.Select(choice => choice.OrganisationId).ToList();
        if (choices.Count != owned.Count || !owned.All(organisation => choices.Contains(organisation.Id)))
            throw new AccountDeletionConflictException(ChangedMessage);

        foreach (var choice in dto.Organisations)
        {
            var hasCandidate = choice.SuccessorId is { } successorId
                ? successorId != user.Id && await _ownershipRepository.FindActiveMemberAsync(choice.OrganisationId, successorId) != null
                    ? true : throw new AccountDeletionConflictException(ChangedMessage)
                : await FindFirstManagerAsync(choice.OrganisationId) != null;
            if (!hasCandidate && !choice.AcceptsDeletion)
                throw new AccountDeletionConflictException(ChangedMessage);
        }
    }

    // Nobody has had an offer for an organisation whose owner is active, so there is nobody to skip.
    private Task<User?> FindFirstManagerAsync(int organisationId) =>
        _ownershipRepository.FindNextCandidateAsync(organisationId, OrganisationRolePolicy.SuccessorRoles, since: _time.Now());

    private async Task<bool> IsLastAdministratorAsync(User user) =>
        user.Role == Roles.Admin && !(await _ownershipRepository.GetActiveAdminIdsAsync()).Any(id => id != user.Id);

    private async Task<User> FindUserAsync(int userId) =>
        await _userRepository.FindByIdAsync(userId) ?? throw new KeyNotFoundException("The account no longer exists.");
    #endregion
}
