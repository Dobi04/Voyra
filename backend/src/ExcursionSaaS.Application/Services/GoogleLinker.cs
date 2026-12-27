using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;

namespace ExcursionSaaS.Application.Services;

public class GoogleLinker : IGoogleLinker
{
    #region Constants and Constructor
    public const string AlreadyConnectedMessage = "A Google account is already connected to this account.";
    public const string TakenMessage = "This Google account is already connected to another Voyra account.";
    public const string ChangedMessage = "Your account has just changed. Please start again.";

    private readonly IUserRepository _userRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IEmailQueue _emailQueue;

    public GoogleLinker(
        IUserRepository userRepository,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService,
        IEmailQueue emailQueue)
    {
        _userRepository = userRepository;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
        _emailQueue = emailQueue;
    }
    #endregion

    #region Public Methods
    public async Task ConnectAsync(User user, string subject)
    {
        if (user.GoogleSubject != null)
            throw new InvalidOperationException(AlreadyConnectedMessage);

        user.GoogleSubject = subject;
        user.GoogleConnectedAt = DateTime.UtcNow;
        // Signs out every session. Two simultaneous requests cannot both save the same new number.
        user.SessionVersion++;
        await _auditLogRepository.AddAsync(AccountAudit.Entry(user, AuditAction.GoogleConnected, _currentUserService.IpAddress));

        var result = await _userRepository.TrySaveChangesAsync();
        if (result != SaveResult.Saved)
            throw new InvalidOperationException(result == SaveResult.GoogleAccountTaken ? TakenMessage : ChangedMessage);

        _emailQueue.Enqueue(new QueuedEmail(user.Email, GoogleChangedEmail.Subject(isConnected: true),
            GoogleChangedEmail.BuildHtml(isConnected: true, user.Name)));
    }
    #endregion
}
