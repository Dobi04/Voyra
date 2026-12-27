using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using System.Text.Json;

namespace ExcursionSaaS.Application.Services;

public class SecondFactorVerifier : ISecondFactorVerifier
{
    #region Constants and Constructor
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan AttemptPeriod = TimeSpan.FromMinutes(15);

    public const string WrongCodeMessage =
        "The code is wrong, expired or already used. Enter the newest code from your app, or a recovery code.";
    public const string LimitMessage = "Too many wrong attempts. Please try again in 15 minutes.";

    private const int AppCodeLength = 6;

    private readonly IUserMfaRepository _mfaRepository;
    private readonly ISecretProtector _secretProtector;
    private readonly ITotpService _totpService;
    private readonly IFirstFactorVerifier _firstFactorVerifier;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;

    public SecondFactorVerifier(
        IUserMfaRepository mfaRepository,
        ISecretProtector secretProtector,
        ITotpService totpService,
        IFirstFactorVerifier firstFactorVerifier,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService)
    {
        _mfaRepository = mfaRepository;
        _secretProtector = secretProtector;
        _totpService = totpService;
        _firstFactorVerifier = firstFactorVerifier;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
    }
    #endregion

    #region Verification
    public async Task<SecondFactor?> VerifyAsync(User user, string code, string operation, FirstFactor firstFactor)
    {
        // Reserved before anything is checked, so simultaneous requests cannot exceed the limit.
        if (!await _mfaRepository.TryReserveAttemptAsync(user.Id, MaxFailedAttempts, AttemptPeriod))
        {
            await WriteFailureAsync(user, operation, "LimitReached");
            throw new TooManyAttemptsException(LimitMessage);
        }

        if (!await _firstFactorVerifier.IsValidAsync(user, firstFactor))
        {
            await WriteFailureAsync(user, operation, user.PasswordHash != null ? "WrongPassword" : "NoGoogleConfirmation");
            return null;
        }

        var normalizedCode = UserCodeService.Normalize(code);
        var isAppCode = normalizedCode.Length == AppCodeLength && normalizedCode.All(char.IsAsciiDigit);
        var isCorrect = isAppCode
            ? await TryUseAppCodeAsync(user.Id, normalizedCode)
            : await _mfaRepository.TryUseRecoveryCodeAsync(user.Id, RecoveryCodes.Hash(normalizedCode, user.Id));

        if (!isCorrect)
        {
            await WriteFailureAsync(user, operation, "WrongCode");
            return null;
        }

        // Last, so a mistyped code does not send the user back to Google.
        if (!await _firstFactorVerifier.TryUseAsync(user, firstFactor))
        {
            await WriteFailureAsync(user, operation, "UsedGoogleConfirmation");
            return null;
        }

        await _mfaRepository.ReleaseAttemptAsync(user.Id);
        return isAppCode ? SecondFactor.AuthenticatorApp : SecondFactor.RecoveryCode;
    }

    private async Task<bool> TryUseAppCodeAsync(int userId, string code)
    {
        var protectedSecret = (await _mfaRepository.FindAsync(userId))?.Secret;
        var secret = protectedSecret == null ? null : _secretProtector.Unprotect(protectedSecret, userId);
        var step = secret == null ? null : _totpService.FindStep(secret, code);

        return step != null && await _mfaRepository.TryUseStepAsync(userId, protectedSecret!, step.Value);
    }
    #endregion

    #region Audit
    private async Task WriteFailureAsync(User user, string operation, string reason)
    {
        await _auditLogRepository.AddAsync(new AuditLog
        {
            EntityName = nameof(User),
            EntityId = user.Id.ToString(),
            Action = AuditAction.MfaFailed,
            UserId = user.Id,
            Username = user.Username,
            IpAddress = _currentUserService.IpAddress,
            Timestamp = DateTime.UtcNow,
            NewValues = JsonSerializer.Serialize(new { Operation = operation, Reason = reason })
        });
        await _auditLogRepository.SaveChangesAsync();
    }
    #endregion
}
