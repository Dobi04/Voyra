using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Accounts;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ExcursionSaaS.Application.Services;

public class AuthService : IAuthServices
{
    #region Constants and Constructors
    private const int VerificationCodeValidityMinutes = 5;
    private const int MaxFailedVerificationAttempts = 5;
    private const int VerificationCodeResendIntervalSeconds = 60;
    private const int MaxVerificationCodeResends = 5;

    public const string UsernameTakenMessage = "This username is already in use.";
    /// <summary>How a sign-in is marked in the audit log. A sign-in with a password has no mark.</summary>
    internal const string GoogleMethod = "Google";

    private readonly IUserRepository _userRepository;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IEmailQueue _emailQueue;
    private static string? _dummyPasswordHash;
    
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IMfaTokenService _mfaTokenService;
    private readonly ISecondFactorVerifier _secondFactorVerifier;
    private readonly IGoogleLinker _googleLinker;
    private readonly IAccountRestoreService _restoreService;
    private readonly TimeProvider _time;

    public AuthService(
        IUserRepository userRepository,
        IJwtTokenGenerator jwtTokenGenerator,
        IPasswordHasher passwordHasher,
        IEmailQueue emailQueue,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService,
        IMfaTokenService mfaTokenService,
        ISecondFactorVerifier secondFactorVerifier,
        IGoogleLinker googleLinker,
        IAccountRestoreService restoreService,
        TimeProvider time)
    {
        _userRepository = userRepository;
        _jwtTokenGenerator = jwtTokenGenerator;
        _passwordHasher = passwordHasher;
        _emailQueue = emailQueue;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
        _mfaTokenService = mfaTokenService;
        _secondFactorVerifier = secondFactorVerifier;
        _googleLinker = googleLinker;
        _restoreService = restoreService;
        _time = time;
    }
    #endregion

    #region Login
    public async Task<AuthResponseDTO> LoginAsync(LogInDTO dto)
    {
        var user = await _userRepository.FindByUsernameAsync(dto.Username);
        if (user != null && AccountDeletionPolicy.IsPastDue(user, _time.Now()))
            user = null;

        _dummyPasswordHash ??= _passwordHasher.Hash("dummy-password-for-timing");
        var passwordOk = _passwordHasher.Verify(dto.Password, user?.PasswordHash ?? _dummyPasswordHash);

        // Without a password, the dummy hash is only for timing. Its text is public, so a match must not sign anyone in.
        if (user?.PasswordHash == null || !passwordOk)
        {
            await WriteLoginAuditAsync(user, dto.Username, AuditAction.LoginFailed);
            throw new UnauthorizedAccessException("Wrong username or password");
        }

        if (!user.isEmailVerified)
            throw new UnauthorizedAccessException("Email is not verified, please verify your email before logging in");

        // Recorded as a sign-in only after the second step.
        if (user.MfaEnabledAt != null)
            return new AuthResponseDTO { MfaRequired = true, MfaToken = _mfaTokenService.Generate(user) };

        // Only now, so a wrong password or code never shows that the account is deleted.
        if (user.DeactivatedAt != null)
            return CreateRestoreAnswer(user);

        await WriteLoginAuditAsync(user, dto.Username, AuditAction.Login);

        return new AuthResponseDTO
        {
            Token = _jwtTokenGenerator.GenerateToken(user),
            Username = user.Username,
            Role = user.Role.ToString()
        };
    }

    public async Task<AuthResponseDTO> LoginWithMfaAsync(string? mfaToken, string code)
    {
        var claims = _mfaTokenService.Read(mfaToken);
        var user = claims == null ? null : await _userRepository.FindByIdAsync(claims.UserId);

        // A password reset or a changed MFA setup increases the version, so an older password check is not enough.
        if (user?.MfaEnabledAt == null || user.SessionVersion != claims!.SessionVersion || AccountDeletionPolicy.IsPastDue(user, _time.Now()))
            throw new UnauthorizedAccessException("This login has expired. Please start again.");

        var factor = await _secondFactorVerifier.VerifyAsync(user, code, "Login", new FirstFactor.CheckedByLogin())
            ?? throw new InvalidOperationException(SecondFactorVerifier.WrongCodeMessage);

        // A deleted account can only be restored, so nothing else about it changes here.
        if (user.DeactivatedAt != null)
            return CreateRestoreAnswer(user);

        if (claims.GoogleSubjectToConnect != null)
            await _googleLinker.ConnectAsync(user, claims.GoogleSubjectToConnect);

        await WriteLoginAuditAsync(user, user.Username, AuditAction.Login, claims.IsGoogle
            ? JsonSerializer.Serialize(new { Method = GoogleMethod, SecondFactor = factor.ToString() })
            : JsonSerializer.Serialize(new { SecondFactor = factor.ToString() }));

        return new AuthResponseDTO
        {
            Token = _jwtTokenGenerator.GenerateToken(user),
            Username = user.Username,
            Role = user.Role.ToString()
        };
    }

    private AuthResponseDTO CreateRestoreAnswer(User user) =>
        new() { RestoreRequired = true, RestoreToken = _restoreService.CreateToken(user) };

    private async Task WriteLoginAuditAsync(User? user, string username, AuditAction action, string? details = null)
    {
        var auditLog = new AuditLog
        {
            EntityName = nameof(User),
            EntityId = user?.Id.ToString() ?? "N/A",
            Action = action,
            UserId = user?.Id,
            Username = username.Length > 50 ? username[..50] : username,
            IpAddress = _currentUserService.IpAddress,
            Timestamp = DateTime.UtcNow,
            NewValues = details
        };
        await _auditLogRepository.AddAsync(auditLog);
        await _auditLogRepository.SaveChangesAsync();
    }
    #endregion

    #region Registration
    public async Task<MessageResponseDTO> RegisterAsync(RegistrationDTO dto)
    {
        // Hashing is slow, so it runs for existing accounts too. Otherwise the response time would reveal them.
        var passwordHash = _passwordHasher.Hash(dto.Password);

        var existingUsername = await _userRepository.FindByUsernameAsync(dto.Username);
        var existingEmail = await _userRepository.FindByEmailAsync(dto.Email);
        if (existingUsername != null)
            throw new InvalidOperationException(UsernameTakenMessage);

        // An email in use is not reported. The registration is stored anyway, because it reserves the username: a username
        // that stayed free would show that the email has an account. Only the email with the code is not sent.
        var pendingUsername = await _userRepository.FindPendingByUsernameAsync(dto.Username);
        var pendingEmail = await _userRepository.FindPendingByEmailAsync(dto.Email);

        var now = DateTime.UtcNow;
        var isUsernameLocked = pendingUsername != null && pendingUsername.VerificationCodeExpiry >= now;
        var isEmailLocked = pendingEmail != null && pendingEmail.VerificationCodeExpiry >= now;

        if (isEmailLocked || isUsernameLocked)
            return new MessageResponseDTO
            {
                Message = "Registration successful. Please check your email for the verification code."
            };

        if (pendingUsername != null)
            await _userRepository.RemovePendingAsync(pendingUsername);
        if (pendingEmail != null)
            await _userRepository.RemovePendingAsync(pendingEmail);

        var code = GenerateVerificationCode();
        var pendingRegistration = new PendingUserRegistration
        {
            Name = dto.Name,
            Surname = dto.Surname,
            Username = dto.Username,
            Email = dto.Email,
            PasswordHash = passwordHash,
            VerificationCode = code,
            VerificationCodeExpiry = DateTime.UtcNow.AddMinutes(VerificationCodeValidityMinutes),
            LastCodeSentAt = now
        };

        await _userRepository.AddPendingAsync(pendingRegistration);
        await _userRepository.SaveChangesAsync();

        // Sent after the response: waiting for the mail server, or its error, would reveal that the account is new.
        if (existingEmail == null)
            _emailQueue.Enqueue(new QueuedEmail(pendingRegistration.Email, VerificationEmail.Subject,
                VerificationEmail.BuildHtml(pendingRegistration.Name, code, VerificationCodeValidityMinutes)));

        return new MessageResponseDTO
        {
            Message = "Registration successful. Please check your email for the verification code."
        };
    }
    #endregion

    #region Email Verification
    public async Task<MessageResponseDTO> ResendVerificationCodeAsync(ResendVerificationCodeDTO dto)
    {
        var pendingRegistration = await _userRepository.FindPendingByEmailAsync(dto.Email);
        if (pendingRegistration == null)
        {
            return new MessageResponseDTO { Message = "A new code has been sent." };
        }

        if (pendingRegistration.FailedVerificationAttempts >= MaxFailedVerificationAttempts)
            return new MessageResponseDTO { Message = "A new code has been sent." };

        var now = DateTime.UtcNow;
        if (pendingRegistration.ResendCount >= MaxVerificationCodeResends ||
            now - pendingRegistration.LastCodeSentAt < TimeSpan.FromSeconds(VerificationCodeResendIntervalSeconds))
            return new MessageResponseDTO { Message = "A new code has been sent." };

        var code = GenerateVerificationCode();
        pendingRegistration.VerificationCode = code;
        pendingRegistration.VerificationCodeExpiry = now.AddMinutes(VerificationCodeValidityMinutes);
        pendingRegistration.FailedVerificationAttempts = 0;
        pendingRegistration.ResendCount++;
        pendingRegistration.LastCodeSentAt = now;

        await _userRepository.SaveChangesAsync();

        // The registration of an email that already has an account only reserves the username.
        if (await _userRepository.FindByEmailAsync(pendingRegistration.Email) == null)
            _emailQueue.Enqueue(new QueuedEmail(pendingRegistration.Email, VerificationEmail.Subject,
                VerificationEmail.BuildHtml(pendingRegistration.Name, code, VerificationCodeValidityMinutes, isResend: true)));

        return new MessageResponseDTO { Message = "A new code has been sent." };
    }

    public async Task<AuthResponseDTO> VerifyEmailAsync(VerifyEmailDto dto)
    {
        var pendingRegistration = await _userRepository.FindPendingByEmailAsync(dto.Email);
        if (pendingRegistration == null)
            throw new InvalidOperationException("Invalid email or verification code");

        if (pendingRegistration.FailedVerificationAttempts >= MaxFailedVerificationAttempts)
            throw new InvalidOperationException("Invalid email or verification code");

        var expectedCode = Encoding.UTF8.GetBytes(pendingRegistration.VerificationCode);
        var providedCode = Encoding.UTF8.GetBytes(dto.Code ?? string.Empty);
        if (expectedCode.Length != providedCode.Length ||
            !CryptographicOperations.FixedTimeEquals(expectedCode, providedCode))
        {
            pendingRegistration.FailedVerificationAttempts++;
            await _userRepository.SaveChangesAsync();
            throw new InvalidOperationException("Invalid email or verification code");
        }

        if (pendingRegistration.VerificationCodeExpiry < DateTime.UtcNow)
            throw new InvalidOperationException("Verification code has expired please request a new one");

        // Nobody received this code, so it was guessed.
        if (await _userRepository.FindByEmailAsync(pendingRegistration.Email) != null)
            throw new InvalidOperationException("Invalid email or verification code");

        var user = new User
        {
            Name = pendingRegistration.Name,
            Surname = pendingRegistration.Surname,
            Username = pendingRegistration.Username,
            Email = pendingRegistration.Email,
            PasswordHash = pendingRegistration.PasswordHash,
            isEmailVerified = true
        };

        await _userRepository.Add(user);
        await _userRepository.RemovePendingAsync(pendingRegistration);
        await _userRepository.SaveChangesAsync();

        return new AuthResponseDTO
        {
            Token = _jwtTokenGenerator.GenerateToken(user),
            Username = user.Username,
            Role = user.Role.ToString()
        };
    }

    private static string GenerateVerificationCode()
    {
        return RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
    }
    #endregion
}