using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Services;

public class PasswordResetService : IPasswordResetService
{
    #region Constants and Constructor
    public const string RequestedMessage = "If an account with this email exists, we have sent a code to it.";
    public const string InvalidCodeMessage = "The code is wrong or has expired. Check it or request a new one.";

    private readonly IUserRepository _userRepository;
    private readonly IUserCodeService _codeService;
    private readonly IPasswordAttemptRepository _attemptRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IEmailQueue _emailQueue;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _time;

    public PasswordResetService(
        IUserRepository userRepository,
        IUserCodeService codeService,
        IPasswordAttemptRepository attemptRepository,
        IPasswordHasher passwordHasher,
        IEmailQueue emailQueue,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService,
        TimeProvider time)
    {
        _userRepository = userRepository;
        _codeService = codeService;
        _attemptRepository = attemptRepository;
        _passwordHasher = passwordHasher;
        _emailQueue = emailQueue;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
        _time = time;
    }
    #endregion

    #region Public Methods
    public async Task<MessageResponseDTO> RequestAsync(ForgotPasswordDTO dto)
    {
        var response = new MessageResponseDTO { Message = RequestedMessage };

        // Runs for unknown emails too. Otherwise the response time would reveal accounts.
        var user = await FindUserAsync(dto.Email);
        var code = await _codeService.IssueAsync(user, UserCodePurpose.PasswordReset);
        if (user == null || code == null)
            return response;

        // Always the stored address: the database can treat a different, similar-looking address as equal.
        _emailQueue.Enqueue(new QueuedEmail(user.Email, PasswordResetEmail.Subject,
            PasswordResetEmail.BuildHtml(user.Name, code, UserCodeService.CodeValidityMinutes)));

        return response;
    }

    public async Task<MessageResponseDTO> ResetAsync(ResetPasswordDTO dto)
    {
        var user = await FindUserAsync(dto.Email);
        if (!await _codeService.TryUseAsync(user, UserCodePurpose.PasswordReset, dto.Code))
            throw new InvalidOperationException(InvalidCodeMessage);

        user!.PasswordHash = _passwordHasher.Hash(dto.NewPassword);
        user.SessionVersion++; // Signs the user out everywhere.

        await _auditLogRepository.AddAsync(new AuditLog
        {
            EntityName = nameof(User),
            EntityId = user.Id.ToString(),
            Action = AuditAction.PasswordReset,
            UserId = user.Id,
            Username = user.Username,
            IpAddress = _currentUserService.IpAddress,
            Timestamp = DateTime.UtcNow
        });
        await _userRepository.SaveAndRevokeSessionsAsync(user);
        await _attemptRepository.ClearAsync(user.Id);

        _emailQueue.Enqueue(new QueuedEmail(user.Email, PasswordChangedEmail.Subject, PasswordChangedEmail.BuildHtml(user.Name)));

        return new MessageResponseDTO { Message = "Your password has been changed. You can log in with it now." };
    }

    /// <summary>A deleted account can still reset its password, and stays deleted. After its last day it counts as unknown.</summary>
    private async Task<User?> FindUserAsync(string email) =>
        await _userRepository.FindByEmailAsync(email) is { } user && !AccountDeletionPolicy.IsPastDue(user, _time.Now()) ? user : null;
    #endregion
}
