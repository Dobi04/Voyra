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
using System.Security.Cryptography;

namespace ExcursionSaaS.Application.Services;

public class PasswordResetService : IPasswordResetService
{
    #region Constants and Constructor
    public const string RequestedMessage = "If an account with this email exists, we have sent a code to it.";
    public const string InvalidCodeMessage = "The code is wrong or has expired. Check it or request a new one.";

    public const int CodeValidityMinutes = 15;
    public const int MaxAttempts = 5;
    public const int ResendIntervalSeconds = 60;
    public const int MaxCodesPerPeriod = 5;
    private const int PeriodHours = 1;

    // No characters that are easy to confuse, such as 0 and O or 1 and I.
    private const string CodeAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const int CodeLength = 8;

    // A valid hash of a random value, checked when there is no usable code so that the response time is similar.
    private const string DummyHash = "$2a$11$Hl7VcetI4srr5uFYTvf/W.SWVO7uR2YPqWmW5L4I4pSVti47QIyWi";

    private readonly IUserRepository _userRepository;
    private readonly IUserCodeRepository _codeRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IEmailQueue _emailQueue;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;

    public PasswordResetService(
        IUserRepository userRepository,
        IUserCodeRepository codeRepository,
        IPasswordHasher passwordHasher,
        IEmailQueue emailQueue,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService)
    {
        _userRepository = userRepository;
        _codeRepository = codeRepository;
        _passwordHasher = passwordHasher;
        _emailQueue = emailQueue;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
    }
    #endregion

    #region Public Methods
    public async Task<MessageResponseDTO> RequestAsync(ForgotPasswordDTO dto)
    {
        var response = new MessageResponseDTO { Message = RequestedMessage };

        // Hashing is slow, so it runs for unknown emails too. Otherwise the response time would reveal accounts.
        var code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);
        var codeHash = _passwordHasher.Hash(code);

        var user = await _userRepository.FindByEmailAsync(dto.Email);
        if (user == null)
            return response;

        var now = DateTime.UtcNow;
        var userCode = await _codeRepository.FindAsync(user.Id, UserCodePurpose.PasswordReset);
        if (userCode == null)
        {
            userCode = new UserCode { UserId = user.Id, Purpose = UserCodePurpose.PasswordReset, PeriodStartedAt = now };
            await _codeRepository.AddAsync(userCode);
        }
        else if (now - userCode.PeriodStartedAt >= TimeSpan.FromHours(PeriodHours))
        {
            userCode.PeriodStartedAt = now;
            userCode.SentCount = 0;
        }
        else if (userCode.SentCount >= MaxCodesPerPeriod
            || now - userCode.LastSentAt < TimeSpan.FromSeconds(ResendIntervalSeconds))
        {
            return response;
        }

        userCode.CodeHash = codeHash;
        userCode.ExpiresAt = now.AddMinutes(CodeValidityMinutes);
        userCode.Attempts = 0;
        userCode.LastSentAt = now;
        userCode.SentCount++;
        await _userRepository.SaveChangesAsync();

        // Always the stored address: the database can treat a different, similar-looking address as equal.
        _emailQueue.Enqueue(new QueuedEmail(user.Email, PasswordResetEmail.Subject,
            PasswordResetEmail.BuildHtml(user.Name, code, CodeValidityMinutes)));

        return response;
    }

    public async Task<MessageResponseDTO> ResetAsync(ResetPasswordDTO dto)
    {
        var user = await _userRepository.FindByEmailAsync(dto.Email);
        var userCode = user == null ? null : await _codeRepository.FindAsync(user.Id, UserCodePurpose.PasswordReset);

        var isUsable = userCode != null
            && userCode.ExpiresAt > DateTime.UtcNow
            && await _codeRepository.TryUseAttemptAsync(userCode.Id, MaxAttempts);
        var isCorrect = _passwordHasher.Verify(NormalizeCode(dto.Code), isUsable ? userCode!.CodeHash : DummyHash);

        if (!isUsable || !isCorrect || !await _codeRepository.TryConsumeAsync(userCode!.Id, userCode.CodeHash))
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
        await _userRepository.SaveChangesAsync();

        _emailQueue.Enqueue(new QueuedEmail(user.Email, PasswordChangedEmail.Subject, PasswordChangedEmail.BuildHtml(user.Name)));

        return new MessageResponseDTO { Message = "Your password has been changed. You can log in with it now." };
    }
    #endregion

    #region Helpers
    private static string NormalizeCode(string code) =>
        code.Replace(" ", string.Empty).Replace("-", string.Empty).ToUpperInvariant();
    #endregion
}
