using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.DTOs.MfaDTOs;
using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Services;

public class MfaService : IMfaService
{
    #region Constants and Constructor
    public const int SetupValidityMinutes = 10;
    public const int MaxSetupAttempts = 10;

    public const string WrongEmailCodeMessage = "The password or the code from the email is wrong, or the code has expired.";
    public const string WrongConfirmationMessage =
        "The password or code is wrong, or the code was already used. Enter the newest code from your app, or a recovery code.";
    public const string WrongAppCodeMessage = "The code is wrong or has expired. Check the app and the time on your phone.";
    public const string SetupExpiredMessage = "The setup has expired. Please start again.";
    public const string WrongGoogleSetupMessage =
        "The code from the email is wrong or has expired, or the Google confirmation is no longer valid. Confirm with Google again if the code is right.";
    public const string WrongGoogleConfirmationMessage =
        "The code is wrong or was already used, or the Google confirmation is no longer valid. Confirm with Google again if the code is right.";
    private const string ChangedMessage = "The two-factor settings have just changed. Reload the page and try again.";

    private readonly IUserRepository _userRepository;
    private readonly IUserMfaRepository _mfaRepository;
    private readonly IOrganisationRepository _organisationRepository;
    private readonly IUserCodeService _codeService;
    private readonly IIdentityConfirmationService _confirmationService;
    private readonly ISecretProtector _secretProtector;
    private readonly ITotpService _totpService;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly IEmailQueue _emailQueue;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;

    public MfaService(
        IUserRepository userRepository,
        IUserMfaRepository mfaRepository,
        IOrganisationRepository organisationRepository,
        IUserCodeService codeService,
        IIdentityConfirmationService confirmationService,
        ISecretProtector secretProtector,
        ITotpService totpService,
        IJwtTokenGenerator jwtTokenGenerator,
        IEmailQueue emailQueue,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService)
    {
        _userRepository = userRepository;
        _mfaRepository = mfaRepository;
        _organisationRepository = organisationRepository;
        _codeService = codeService;
        _confirmationService = confirmationService;
        _secretProtector = secretProtector;
        _totpService = totpService;
        _jwtTokenGenerator = jwtTokenGenerator;
        _emailQueue = emailQueue;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
    }
    #endregion

    #region Status
    public async Task<MfaStatusDTO> GetStatusAsync(int userId)
    {
        var user = await FindUserAsync(userId);
        return new MfaStatusDTO
        {
            // The database does not store the kind, and without it browsers would read the value as local time.
            EnabledAt = user.MfaEnabledAt is { } enabledAt ? DateTime.SpecifyKind(enabledAt, DateTimeKind.Utc) : null,
            IsRequired = await IsRequiredAsync(user),
            HasPassword = user.PasswordHash != null,
            RecoveryCodesLeft = user.MfaEnabledAt == null ? 0 : await _mfaRepository.CountRecoveryCodesAsync(userId)
        };
    }
    #endregion

    #region Setup and Replacement
    public async Task<MessageResponseDTO> SendSetupCodeAsync(int userId)
    {
        var user = await FindUserAsync(userId);
        EnsureDisabled(user);

        var code = await _codeService.IssueAsync(user, UserCodePurpose.MfaSetup)
            ?? throw new TooManyAttemptsException(UserCodeService.LimitMessage);

        _emailQueue.Enqueue(new QueuedEmail(user.Email, MfaSetupCodeEmail.Subject,
            MfaSetupCodeEmail.BuildHtml(user.Name, code, UserCodeService.CodeValidityMinutes)));

        return new MessageResponseDTO { Message = "We have sent a code to your email address." };
    }

    public async Task<MfaSetupDTO> StartSetupAsync(int userId, IdentityConfirmation confirmation)
    {
        var user = await FindUserAsync(userId);
        EnsureDisabled(user);

        if (!await _confirmationService.ConfirmAsync(user, IdentityAction.MfaSetup, confirmation))
            throw new InvalidOperationException(user.PasswordHash != null ? WrongEmailCodeMessage : WrongGoogleSetupMessage);

        return await CreatePendingAppAsync(user);
    }

    public async Task<MfaSetupDTO> StartReplacementAsync(int userId, IdentityConfirmation confirmation)
    {
        var user = await ConfirmIdentityAsync(userId, confirmation, IdentityAction.MfaReplaceApp);
        return await CreatePendingAppAsync(user);
    }

    public async Task<MfaConfirmedDTO> ConfirmAppAsync(int userId, MfaCodeDTO dto)
    {
        var user = await FindUserAsync(userId);
        var mfa = await _mfaRepository.FindAsync(userId);

        if (mfa?.PendingSecret == null
            || mfa.PendingExpiresAt <= DateTime.UtcNow
            || !await _mfaRepository.TryUsePendingAttemptAsync(userId, mfa.PendingSecret, MaxSetupAttempts))
            throw new InvalidOperationException(SetupExpiredMessage);

        var secret = _secretProtector.Unprotect(mfa.PendingSecret, userId)
            ?? throw new InvalidOperationException(SetupExpiredMessage);
        var step = _totpService.FindStep(secret, UserCodeService.Normalize(dto.Code))
            ?? throw new InvalidOperationException(WrongAppCodeMessage);

        var isReplacement = user.MfaEnabledAt != null;
        mfa.Secret = mfa.PendingSecret;
        mfa.LastUsedStep = step; // This code cannot be used again to sign in.
        mfa.PendingSecret = null;
        mfa.PendingExpiresAt = null;
        mfa.Version++;

        List<string> codes = [];
        if (!isReplacement)
        {
            user.MfaEnabledAt = DateTime.UtcNow;
            codes = await ReplaceRecoveryCodesAsync(userId);
        }

        user.SessionVersion++; // Signs out the other sessions. This one gets a new token.
        await SaveAsync(user, isReplacement ? AuditAction.MfaAppReplaced : AuditAction.MfaEnabled);
        Notify(user, isReplacement ? MfaChange.AppReplaced : MfaChange.Enabled);

        return new MfaConfirmedDTO { RecoveryCodes = codes, Token = _jwtTokenGenerator.GenerateToken(user) };
    }

    private async Task<MfaSetupDTO> CreatePendingAppAsync(User user)
    {
        var mfa = await _mfaRepository.FindAsync(user.Id);
        if (mfa == null)
        {
            mfa = new UserMfa { UserId = user.Id };
            await _mfaRepository.AddAsync(mfa);
        }

        var secret = _totpService.GenerateSecret();
        mfa.PendingSecret = _secretProtector.Protect(secret, user.Id);
        mfa.PendingExpiresAt = DateTime.UtcNow.AddMinutes(SetupValidityMinutes);
        mfa.PendingAttempts = 0;
        mfa.Version++;
        if (!await _mfaRepository.TrySaveChangesAsync())
            throw new InvalidOperationException(ChangedMessage);

        return new MfaSetupDTO
        {
            Uri = _totpService.GetUri(secret, user.Username),
            ManualKey = _totpService.GetManualKey(secret),
            ExpiresAt = mfa.PendingExpiresAt.Value
        };
    }
    #endregion

    #region Recovery Codes and Turning Off
    public async Task<RecoveryCodesDTO> CreateRecoveryCodesAsync(int userId, IdentityConfirmation confirmation)
    {
        var user = await ConfirmIdentityAsync(userId, confirmation, IdentityAction.MfaNewRecoveryCodes);
        var mfa = await FindMfaAsync(userId);

        mfa.Version++;
        var codes = await ReplaceRecoveryCodesAsync(userId);
        await SaveAsync(user, AuditAction.MfaRecoveryCodesCreated);
        Notify(user, MfaChange.RecoveryCodesCreated);

        return new RecoveryCodesDTO { RecoveryCodes = codes };
    }

    public async Task<MessageResponseDTO> DisableAsync(int userId, IdentityConfirmation confirmation)
    {
        await EnsureNotRequiredAsync(await FindUserAsync(userId));

        // Before the transaction, so that rolling it back cannot erase a counted attempt or give a used code back.
        var user = await ConfirmIdentityAsync(userId, confirmation, IdentityAction.MfaDisable);

        // Assigning a role locks the same row, so a role that arrived in the meantime is seen here.
        await _organisationRepository.ExecuteWithUserLockAsync(userId, async () =>
        {
            await EnsureNotRequiredAsync(user);
            var mfa = await FindMfaAsync(userId);

            user.MfaEnabledAt = null;
            _mfaRepository.Remove(mfa);
            _mfaRepository.RemoveRecoveryCodes(await _mfaRepository.GetRecoveryCodesAsync(userId));
            await SaveAsync(user, AuditAction.MfaDisabled);
        });
        Notify(user, MfaChange.Disabled);

        return new MessageResponseDTO { Message = "Two-factor authentication is off." };
    }

    /// <summary>The account role or a role in any organisation can require MFA.</summary>
    private async Task<bool> IsRequiredAsync(User user) =>
        MfaPolicy.IsRequired(user.Role)
        || await _organisationRepository.HasAnyRoleAsync(user.Id, OrganisationRolePolicy.RolesRequiringMfa);

    private async Task EnsureNotRequiredAsync(User user)
    {
        if (await IsRequiredAsync(user))
            throw new UnauthorizedAccessException("Your role requires two-factor authentication, so it cannot be turned off.");
    }

    /// <summary>The caller must also change the version of UserMfa, so simultaneous requests cannot leave two sets.</summary>
    private async Task<List<string>> ReplaceRecoveryCodesAsync(int userId)
    {
        var codes = RecoveryCodes.Generate();
        _mfaRepository.RemoveRecoveryCodes(await _mfaRepository.GetRecoveryCodesAsync(userId));
        await _mfaRepository.AddRecoveryCodesAsync(
            codes.Select(code => new MfaRecoveryCode { UserId = userId, CodeHash = RecoveryCodes.Hash(code, userId) }));
        return codes;
    }
    #endregion

    #region Helpers
    private async Task<User> FindUserAsync(int userId) =>
        await _userRepository.FindByIdAsync(userId) ?? throw new KeyNotFoundException("The account no longer exists.");

    private async Task<UserMfa> FindMfaAsync(int userId) =>
        await _mfaRepository.FindAsync(userId) ?? throw new InvalidOperationException(ChangedMessage);

    private static void EnsureDisabled(User user)
    {
        if (user.MfaEnabledAt != null)
            throw new InvalidOperationException("Two-factor authentication is already on.");
    }

    private async Task<User> ConfirmIdentityAsync(int userId, IdentityConfirmation confirmation, IdentityAction action)
    {
        var user = await FindUserAsync(userId);
        if (user.MfaEnabledAt == null)
            throw new InvalidOperationException("Two-factor authentication is off.");

        if (!await _confirmationService.ConfirmAsync(user, action, confirmation))
            throw new InvalidOperationException(user.PasswordHash != null ? WrongConfirmationMessage : WrongGoogleConfirmationMessage);
        return user;
    }

    private async Task SaveAsync(User user, AuditAction action)
    {
        await _auditLogRepository.AddAsync(new AuditLog
        {
            EntityName = nameof(User),
            EntityId = user.Id.ToString(),
            Action = action,
            UserId = user.Id,
            Username = user.Username,
            IpAddress = _currentUserService.IpAddress,
            Timestamp = DateTime.UtcNow
        });
        if (!await _mfaRepository.TrySaveChangesAsync())
            throw new InvalidOperationException(ChangedMessage);
    }

    private void Notify(User user, MfaChange change) =>
        _emailQueue.Enqueue(new QueuedEmail(user.Email, MfaChangedEmail.Subject(change), MfaChangedEmail.BuildHtml(change, user.Name)));
    #endregion
}
