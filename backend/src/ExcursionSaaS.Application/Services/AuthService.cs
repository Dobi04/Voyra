using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace ExcursionSaaS.Application.Services;

public class AuthService : IAuthServices
{
    #region Constants and Constructors
    private const int VerificationCodeValidityMinutes = 5;
    private const int MaxFailedVerificationAttempts = 5;
    private const int VerificationCodeResendIntervalSeconds = 60;
    private const int MaxVerificationCodeResends = 5;

    private readonly IUserRepository _userRepository;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IEmailSender _emailSender;
    private static string? _dummyPasswordHash;
    
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;

    public AuthService(
        IUserRepository userRepository,
        IJwtTokenGenerator jwtTokenGenerator,
        IPasswordHasher passwordHasher,
        IEmailSender emailSender,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService)
    {
        _userRepository = userRepository;
        _jwtTokenGenerator = jwtTokenGenerator;
        _passwordHasher = passwordHasher;
        _emailSender = emailSender;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
    }
    #endregion

    #region Login
    public async Task<AuthResponseDTO> LoginAsync(LogInDTO dto)
    {
        var user = await _userRepository.FindByUsernameAsync(dto.Username);

        _dummyPasswordHash ??= _passwordHasher.Hash("dummy-password-for-timing");
        var passwordOk = _passwordHasher.Verify(dto.Password, user?.PasswordHash ?? _dummyPasswordHash);

        if (user == null || !passwordOk)
        {
            await WriteLoginAuditAsync(user, dto.Username, AuditAction.LoginFailed);
            throw new UnauthorizedAccessException("Wrong username or password");
        }

        if (!user.isEmailVerified)
            throw new UnauthorizedAccessException("Email is not verified, please verify your email before logging in");

        await WriteLoginAuditAsync(user, dto.Username, AuditAction.Login);

        return new AuthResponseDTO
        {
            Token = _jwtTokenGenerator.GenerateToken(user),
            Username = user.Username,
            Role = user.Role.ToString()
        };
    }

    private async Task WriteLoginAuditAsync(User? user, string username, AuditAction action)
    {
        var auditLog = new AuditLog
        {
            EntityName = nameof(User),
            EntityId = user?.Id.ToString() ?? "N/A",
            Action = action,
            UserId = user?.Id,
            Username = username.Length > 50 ? username[..50] : username,
            IpAddress = _currentUserService.IpAddress,
            Timestamp = DateTime.UtcNow
        };
        await _auditLogRepository.AddAsync(auditLog);
        await _auditLogRepository.SaveChangesAsync();
    }
    #endregion

    #region Registration
    public async Task<MessageResponseDTO> RegisterAsync(RegistrationDTO dto)
    {
        var existingUsername = await _userRepository.FindByUsernameAsync(dto.Username);
        var existingEmail = await _userRepository.FindByEmailAsync(dto.Email);
        if (existingUsername != null || existingEmail != null)
            return new MessageResponseDTO
            {
                Message = "Registration successful. Please check your email for the verification code."
            };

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
            PasswordHash = _passwordHasher.Hash(dto.Password),
            VerificationCode = code,
            VerificationCodeExpiry = DateTime.UtcNow.AddMinutes(VerificationCodeValidityMinutes),
            LastCodeSentAt = now
        };

        await _userRepository.AddPendingAsync(pendingRegistration);
        await _userRepository.SaveChangesAsync();
        await _emailSender.SendEmailAsync(
            pendingRegistration.Email,
            "Account verification",
            $"<p>Hello {WebUtility.HtmlEncode(pendingRegistration.Name)},</p><p>Your verification code is: <b>{code}</b></p>" +
            $"<p>The code is valid for {VerificationCodeValidityMinutes} minutes.</p>");

        return new MessageResponseDTO
        {
            Message = "Registration successful. Please check your email for the verification code."
        };
    }
    #endregion

    #region Role switching
    public async Task<AuthResponseDTO> ChangeRoleAsync(int userId, string role)
    {
        var user = await _userRepository.FindByIdAsync(userId)
            ?? throw new InvalidOperationException("User not found");

        if (!Enum.TryParse<Roles>(role, ignoreCase: true, out var parsedRole) || !Enum.IsDefined(parsedRole))
            throw new InvalidOperationException("invalid role value, this role does not exist");

        // Users may only switch between the non-privileged roles. Admin is never self-assigned.
        if (!IsSelfAssignable(parsedRole))
            throw new InvalidOperationException("This role cannot be self-assigned.");
        if (!IsSelfAssignable(user.Role))
            throw new InvalidOperationException("Administrators cannot change their own role.");

        user.Role = parsedRole;
        await _userRepository.SaveChangesAsync();

        return new AuthResponseDTO
        {
            Token = _jwtTokenGenerator.GenerateToken(user),
            Username = user.Username,
            Role = user.Role.ToString()
        };
    }

    private static bool IsSelfAssignable(Roles role) => role is Roles.User or Roles.Owner;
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
        await _emailSender.SendEmailAsync(
            pendingRegistration.Email,
            "Account verification",
            $"<p>Your new verification code is: <b>{code}</b></p>" +
            $"<p>The code is valid for {VerificationCodeValidityMinutes} minutes.</p>");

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