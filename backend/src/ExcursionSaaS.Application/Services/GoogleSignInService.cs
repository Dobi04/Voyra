using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.GoogleDTOs;
using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Accounts;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using System.Security.Cryptography;
using System.Text;

namespace ExcursionSaaS.Application.Services;

public class GoogleSignInService : IGoogleSignInService
{
    #region Constants and Constructor
    public const int MaxFailedPasswords = 5;
    public static readonly TimeSpan PasswordAttemptPeriod = TimeSpan.FromMinutes(15);

    public const string UnavailableMessage = "Google sign-in is not available right now. Please try again later.";
    public const string ExpiredMessage = "This Google sign-in has expired or was already used. Please start again.";
    public const string CancelledMessage = "You cancelled the Google sign-in. Nothing has changed.";
    public const string FailedMessage = "We could not confirm your Google account. Please try again.";
    public const string EmailNotVerifiedMessage = "Google has not verified the email address of this account, so it cannot be used here.";
    public const string OtherGoogleAccountMessage = "The account with this email address is connected to another Google account. Sign in with that one, or with your password if you have one.";
    public const string AccountEmailNotVerifiedMessage = "The account with this email address has not been verified, so Google cannot be connected to it.";
    public const string WrongGoogleAccountMessage = "This is not the Google account that is connected to your account. Please choose the right one.";
    public const string BeingDeletedMessage = "This account is being deleted permanently and can no longer be restored. You can register again soon.";
    public const string AccountExistsMessage = "An account with this email address already exists. Please start again.";
    public const string WrongPasswordMessage = "The password is wrong.";

    private const int MaxNameLength = 100;
    private const int MaxEmailLength = 100;

    private readonly IGoogleIdentityProvider _google;
    private readonly ITicketProtector _ticketProtector;
    private readonly IGoogleTicketRepository _ticketRepository;
    private readonly IUserRepository _userRepository;
    private readonly IPasswordAttemptRepository _attemptRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly IMfaTokenService _mfaTokenService;
    private readonly IGoogleLinker _linker;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IAccountRestoreService _restoreService;
    private readonly TimeProvider _time;

    public GoogleSignInService(
        IGoogleIdentityProvider google,
        ITicketProtector ticketProtector,
        IGoogleTicketRepository ticketRepository,
        IUserRepository userRepository,
        IPasswordAttemptRepository attemptRepository,
        IPasswordHasher passwordHasher,
        IJwtTokenGenerator jwtTokenGenerator,
        IMfaTokenService mfaTokenService,
        IGoogleLinker linker,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService,
        IAccountRestoreService restoreService,
        TimeProvider time)
    {
        _google = google;
        _ticketProtector = ticketProtector;
        _ticketRepository = ticketRepository;
        _userRepository = userRepository;
        _attemptRepository = attemptRepository;
        _passwordHasher = passwordHasher;
        _jwtTokenGenerator = jwtTokenGenerator;
        _mfaTokenService = mfaTokenService;
        _linker = linker;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
        _restoreService = restoreService;
        _time = time;
    }
    #endregion

    #region Start and Return
    public async Task<GoogleStart> StartAsync(string? returnPath)
    {
        var flow = GoogleFlowTicket.Create(GooglePurpose.SignIn, ReturnPath.Clean(returnPath));
        var url = await _google.CreateAuthorizationUrlAsync(flow.State, flow.Nonce, flow.CodeVerifier)
            ?? throw new InvalidOperationException(UnavailableMessage);
        return new GoogleStart(url, _ticketProtector.Protect(flow));
    }

    public async Task<GoogleReturn> CompleteAsync(string? flowValue, GoogleCallback callback)
    {
        var flow = _ticketProtector.Unprotect<GoogleFlowTicket>(flowValue);
        if (flow == null || !AreEqual(flow.State, callback.State))
            return Fail(ReturnPath.Default, ExpiredMessage);

        // Used up before the code is exchanged, so a copied cookie is refused even at the same moment.
        if (!await _ticketRepository.TryUseAsync(flow.Id, flow.ExpiresAt))
            return Fail(flow.ReturnPath, ExpiredMessage);

        if (!string.IsNullOrEmpty(callback.Error) || string.IsNullOrEmpty(callback.Code))
            return Fail(flow.ReturnPath, callback.Error == "access_denied" ? CancelledMessage : FailedMessage);

        var identity = await _google.RedeemCodeAsync(callback.Code, flow.CodeVerifier, flow.Nonce);
        if (identity == null || identity.Email.Length is 0 or > MaxEmailLength)
            return Fail(flow.ReturnPath, FailedMessage);
        if (!identity.IsEmailVerified)
            return Fail(flow.ReturnPath, EmailNotVerifiedMessage);

        return flow.Reason switch
        {
            GooglePurpose.SignIn => await SignInAsync(flow, identity),
            GooglePurpose.Connect => await PrepareConnectAsync(flow, identity),
            GooglePurpose.Confirm => await PrepareProofAsync(flow, identity),
            _ => Fail(flow.ReturnPath, FailedMessage)
        };
    }

    private async Task<GoogleReturn> SignInAsync(GoogleFlowTicket flow, GoogleIdentity identity)
    {
        var user = await _userRepository.FindByGoogleSubjectAsync(identity.Subject);
        if (user != null)
        {
            if (AccountDeletionPolicy.IsPastDue(user, _time.Now()))
                return Fail(flow.ReturnPath, BeingDeletedMessage);

            // Google replaces only the password. Recorded as a sign-in only after the second step.
            if (user.MfaEnabledAt != null)
                return Next(GoogleStepTicket.Create(GoogleStep.MfaRequired, flow.ReturnPath)) with { MfaToken = _mfaTokenService.Generate(user, isGoogle: true) };
            if (user.DeactivatedAt != null)
                return Next(GoogleStepTicket.Create(GoogleStep.RestoreRequired, flow.ReturnPath)) with { RestoreToken = _restoreService.CreateToken(user) };

            await WriteAuditAsync(user, AuditAction.Login);
            return Next(GoogleStepTicket.Create(GoogleStep.SignedIn, flow.ReturnPath)) with { SessionToken = _jwtTokenGenerator.GenerateToken(user) };
        }

        var userWithEmail = await _userRepository.FindByEmailAsync(identity.Email);
        if (userWithEmail == null)
            return Next(GoogleStepTicket.Create(GoogleStep.ChooseUsername, flow.ReturnPath) with { Identity = identity });

        // Only the owner of this email address sees the message.
        if (AccountDeletionPolicy.IsPastDue(userWithEmail, _time.Now()))
            return Fail(flow.ReturnPath, BeingDeletedMessage);
        if (userWithEmail.GoogleSubject != null)
        {
            await WriteAuditAsync(userWithEmail, AuditAction.LoginFailed, "OtherGoogleAccount");
            return Fail(flow.ReturnPath, OtherGoogleAccountMessage);
        }
        if (!userWithEmail.isEmailVerified)
        {
            await WriteAuditAsync(userWithEmail, AuditAction.LoginFailed, "EmailNotVerified");
            return Fail(flow.ReturnPath, AccountEmailNotVerifiedMessage);
        }

        return Next(GoogleStepTicket.Create(GoogleStep.EnterPassword, flow.ReturnPath) with
        {
            Identity = identity, UserId = userWithEmail.Id, SessionVersion = userWithEmail.SessionVersion
        });
    }

    private async Task<GoogleReturn> PrepareConnectAsync(GoogleFlowTicket flow, GoogleIdentity identity)
    {
        var user = await FindFlowUserAsync(flow);
        if (user == null)
            return Fail(flow.ReturnPath, ExpiredMessage);
        if (user.GoogleSubject != null)
            return Fail(flow.ReturnPath, GoogleLinker.AlreadyConnectedMessage);
        if (await _userRepository.FindByGoogleSubjectAsync(identity.Subject) != null)
            return Fail(flow.ReturnPath, GoogleLinker.TakenMessage);

        // Only the session of the same user can finish this. The Strict session cookie is not sent with this request.
        return Next(GoogleStepTicket.Create(GoogleStep.Connect, flow.ReturnPath) with
        {
            Identity = identity, UserId = user.Id, SessionVersion = user.SessionVersion
        });
    }

    private async Task<GoogleReturn> PrepareProofAsync(GoogleFlowTicket flow, GoogleIdentity identity)
    {
        var user = await FindFlowUserAsync(flow);
        if (user == null || flow.Action is not { } action)
            return Fail(flow.ReturnPath, ExpiredMessage);
        if (user.GoogleSubject != identity.Subject)
            return Fail(flow.ReturnPath, WrongGoogleAccountMessage);

        var proof = GoogleProofTicket.Create(user.Id, user.SessionVersion, identity.Subject, action);
        return Next(GoogleStepTicket.Create(GoogleStep.Confirmed, flow.ReturnPath) with { Action = action }) with { Proof = _ticketProtector.Protect(proof) };
    }
    #endregion

    #region Result
    public async Task<GoogleResultDTO> GetResultAsync(string? stepValue)
    {
        var step = _ticketProtector.Unprotect<GoogleStepTicket>(stepValue);
        if (step == null)
            return new GoogleResultDTO { Step = GoogleStep.Error, Message = ExpiredMessage };

        return new GoogleResultDTO
        {
            Step = step.Step,
            Message = step.Message,
            ReturnPath = step.ReturnPath,
            Action = step.Action,
            Email = step.Identity?.Email,
            Name = Shorten(step.Identity?.Name),
            Surname = Shorten(step.Identity?.Surname),
            SuggestedUsername = step.Step == GoogleStep.ChooseUsername ? await SuggestUsernameAsync(step.Identity!) : null
        };
    }

    // Ignores unfinished registrations: a suggestion that avoided them would show which ones exist.
    private async Task<string?> SuggestUsernameAsync(GoogleIdentity identity)
    {
        var suggestion = UsernameSuggestion.Create(identity);
        for (var attempt = 0; attempt < UsernameSuggestion.MaxAttempts; attempt++)
        {
            if (await _userRepository.FindByUsernameAsync(suggestion) == null)
                return suggestion;
            suggestion = UsernameSuggestion.CreateWithNumber(identity);
        }
        return null;
    }
    #endregion

    #region Registration and Linking
    public async Task<AuthResponseDTO> RegisterAsync(string? stepValue, GoogleRegistrationDTO dto)
    {
        var step = ReadStep(stepValue, GoogleStep.ChooseUsername);
        var identity = step.Identity!;

        if (await _userRepository.FindByGoogleSubjectAsync(identity.Subject) != null
            || await _userRepository.FindByEmailAsync(identity.Email) != null)
            throw new InvalidOperationException(AccountExistsMessage);
        if (await _userRepository.FindByUsernameAsync(dto.Username) != null)
            throw new InvalidOperationException(AuthService.UsernameTakenMessage);

        // Google has verified the address, so an unfinished registration with it cannot belong to anyone else. The
        // database also treats similar addresses as equal, and those must not be removed.
        var pendingEmail = await _userRepository.FindPendingByEmailAsync(identity.Email);
        var isSameEmail = string.Equals(pendingEmail?.Email, identity.Email, StringComparison.OrdinalIgnoreCase);
        var pendingUsername = await _userRepository.FindPendingByUsernameAsync(dto.Username);

        if (pendingUsername != null && !(isSameEmail && pendingUsername.Id == pendingEmail!.Id))
        {
            if (pendingUsername.VerificationCodeExpiry >= DateTime.UtcNow)
                throw new InvalidOperationException(AuthService.UsernameTakenMessage);
            await _userRepository.RemovePendingAsync(pendingUsername);
        }
        if (isSameEmail)
            await _userRepository.RemovePendingAsync(pendingEmail!);

        var user = new User
        {
            Name = dto.Name,
            Surname = dto.Surname,
            Username = dto.Username,
            Email = identity.Email,
            isEmailVerified = true,
            GoogleSubject = identity.Subject,
            GoogleConnectedAt = DateTime.UtcNow
        };
        await _userRepository.Add(user);
        _ticketRepository.UseWithNextSave(step.Id, step.ExpiresAt);

        var result = await _userRepository.TrySaveChangesAsync();
        if (result != SaveResult.Saved)
            throw new InvalidOperationException(result switch
            {
                SaveResult.UsernameTaken => AuthService.UsernameTakenMessage,
                SaveResult.EmailTaken or SaveResult.GoogleAccountTaken => AccountExistsMessage,
                _ => ExpiredMessage
            });

        await WriteAuditAsync(user, AuditAction.Login);
        return CreateSession(user);
    }

    public async Task<AuthResponseDTO> LinkAsync(string? stepValue, GoogleLinkDTO dto)
    {
        var step = ReadStep(stepValue, GoogleStep.EnterPassword);
        var user = await _userRepository.FindByIdAsync(step.UserId!.Value);
        if (user?.PasswordHash == null || user.SessionVersion != step.SessionVersion || user.GoogleSubject != null
            || AccountDeletionPolicy.IsPastDue(user, _time.Now()))
            throw new InvalidOperationException(ExpiredMessage);

        // Counted before the password is checked, so simultaneous requests cannot exceed the limit.
        if (!await _attemptRepository.TryReserveAttemptAsync(user.Id, MaxFailedPasswords, PasswordAttemptPeriod))
        {
            await WriteAuditAsync(user, AuditAction.LoginFailed, "LimitReached");
            throw new TooManyAttemptsException(SecondFactorVerifier.LimitMessage);
        }
        if (!_passwordHasher.Verify(dto.Password, user.PasswordHash))
        {
            await WriteAuditAsync(user, AuditAction.LoginFailed, "WrongPassword");
            throw new InvalidOperationException(WrongPasswordMessage);
        }
        await _attemptRepository.ReleaseAttemptAsync(user.Id);

        if (!await _ticketRepository.TryUseAsync(step.Id, step.ExpiresAt))
            throw new InvalidOperationException(ExpiredMessage);

        // AuthService connects the account after the second step. Until then, nothing changes.
        if (user.MfaEnabledAt != null)
            return new AuthResponseDTO
            {
                MfaRequired = true,
                MfaToken = _mfaTokenService.Generate(user, isGoogle: true, googleSubjectToConnect: step.Identity!.Subject)
            };

        // Google is not connected to a deleted account. The user can do that after restoring it.
        if (user.DeactivatedAt != null)
            return new AuthResponseDTO { RestoreRequired = true, RestoreToken = _restoreService.CreateToken(user) };

        await _linker.ConnectAsync(user, step.Identity!.Subject);
        await WriteAuditAsync(user, AuditAction.Login);
        return CreateSession(user);
    }
    #endregion

    #region Helpers
    private GoogleStepTicket ReadStep(string? value, GoogleStep expected)
    {
        var step = _ticketProtector.Unprotect<GoogleStepTicket>(value);
        return step?.Step == expected ? step : throw new InvalidOperationException(ExpiredMessage);
    }

    private async Task<User?> FindFlowUserAsync(GoogleFlowTicket flow)
    {
        var user = flow.UserId is { } id ? await _userRepository.FindByIdAsync(id) : null;
        return user?.SessionVersion == flow.SessionVersion ? user : null;
    }

    private GoogleReturn Next(GoogleStepTicket step) => new(_ticketProtector.Protect(step));

    private GoogleReturn Fail(string returnPath, string message) =>
        Next(GoogleStepTicket.Create(GoogleStep.Error, returnPath) with { Message = message });

    private AuthResponseDTO CreateSession(User user) => new()
    {
        Token = _jwtTokenGenerator.GenerateToken(user),
        Username = user.Username,
        Role = user.Role.ToString()
    };

    private async Task WriteAuditAsync(User user, AuditAction action, string? reason = null)
    {
        object details = reason == null ? new { Method = AuthService.GoogleMethod } : new { Method = AuthService.GoogleMethod, Reason = reason };
        await _auditLogRepository.AddAsync(AccountAudit.Entry(user, action, _currentUserService.IpAddress, details));
        await _auditLogRepository.SaveChangesAsync();
    }

    private static string? Shorten(string? name) => name?.Length > MaxNameLength ? name[..MaxNameLength] : name;

    private static bool AreEqual(string expected, string? actual) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual ?? string.Empty));
    #endregion
}
