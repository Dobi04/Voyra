using ExcursionSaaS.Application.DTOs.AccountDTOs;
using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Accounts;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Organisations;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using System.Security.Cryptography;

namespace ExcursionSaaS.Application.Services;

/// <summary>A correct login to a deleted account. It has its own encryption key, so nothing accepts it as a session.</summary>
/// <param name="SessionVersion">Restoring and a password reset increase it, so the ticket works once and only for the current state.</param>
public sealed record AccountRestoreTicket(string Id, DateTime ExpiresAt, int UserId, int SessionVersion) : ITicket
{
    public const int ValidityMinutes = 10;
    public static string Purpose => "account-restore";
}

public class AccountRestoreService : IAccountRestoreService
{
    #region Constants and Constructor
    public const string ExpiredMessage = "This confirmation has expired. Please log in again.";
    private const int TicketIdLength = 32;

    private readonly IUserRepository _userRepository;
    private readonly IOwnershipRepository _ownershipRepository;
    private readonly IOwnershipTransferProcess _process;
    private readonly ITicketProtector _ticketProtector;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IEmailQueue _emailQueue;
    private readonly TimeProvider _time;

    public AccountRestoreService(
        IUserRepository userRepository,
        IOwnershipRepository ownershipRepository,
        IOwnershipTransferProcess process,
        ITicketProtector ticketProtector,
        IJwtTokenGenerator jwtTokenGenerator,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService,
        IEmailQueue emailQueue,
        TimeProvider time)
    {
        _userRepository = userRepository;
        _ownershipRepository = ownershipRepository;
        _process = process;
        _ticketProtector = ticketProtector;
        _jwtTokenGenerator = jwtTokenGenerator;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
        _emailQueue = emailQueue;
        _time = time;
    }
    #endregion

    #region Public Methods
    public string CreateToken(User user) => _ticketProtector.Protect(new AccountRestoreTicket(
        RandomNumberGenerator.GetHexString(TicketIdLength), _time.Now().AddMinutes(AccountRestoreTicket.ValidityMinutes), user.Id, user.SessionVersion));

    public async Task<AccountRestoreDTO> GetAsync(string? token)
    {
        var user = await FindUserAsync(ReadTicket(token));
        return new AccountRestoreDTO { Username = user.Username, DeletionDate = user.DeletionDueAt!.Value.AsUtc() };
    }

    public async Task<AuthResponseDTO> RestoreAsync(string? token)
    {
        var ticket = ReadTicket(token);
        var (user, emails) = await _ownershipRepository.ExecuteWithLocksAsync(
            async () => new RowLocks(await _ownershipRepository.GetAffectedOrganisationIdsAsync(ticket.UserId), [ticket.UserId]),
            async () =>
            {
                List<QueuedEmail> collected = [];
                var restored = await FindUserAsync(ticket);
                var actor = AuditActor.From(restored, _currentUserService);

                restored.DeactivatedAt = null;
                restored.DeletionDueAt = null;
                restored.SessionVersion++;
                await _auditLogRepository.AddAsync(actor.Entry(nameof(User), restored.Id, AuditAction.AccountRestored, _time.Now()));
                await _userRepository.SaveChangesAsync();

                // Organisations that somebody has taken over are not here: the user is only a member there now.
                foreach (var organisation in await _ownershipRepository.GetOwnedAsync(restored.Id))
                    await _process.CancelAsync(organisation, actor, collected);

                collected.Add(new QueuedEmail(restored.Email, AccountRestoredEmail.Subject, AccountRestoredEmail.BuildHtml(restored.Name)));
                return (restored, collected);
            });
        emails.ForEach(_emailQueue.Enqueue);

        return new AuthResponseDTO { Token = _jwtTokenGenerator.GenerateToken(user), Username = user.Username, Role = user.Role.ToString() };
    }
    #endregion

    #region Helpers
    private AccountRestoreTicket ReadTicket(string? token) =>
        _ticketProtector.Unprotect<AccountRestoreTicket>(token) is { } ticket && ticket.ExpiresAt > _time.Now()
            ? ticket
            : throw new UnauthorizedAccessException(ExpiredMessage);

    private async Task<User> FindUserAsync(AccountRestoreTicket ticket) =>
        await _userRepository.FindByIdAsync(ticket.UserId) is { DeactivatedAt: not null } user
            && user.SessionVersion == ticket.SessionVersion
            && !AccountDeletionPolicy.IsPastDue(user, _time.Now())
                ? user
                : throw new UnauthorizedAccessException(ExpiredMessage);
    #endregion
}
