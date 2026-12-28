using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.DTOs.GoogleDTOs;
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

public class GoogleAccountService : IGoogleAccountService
{
    #region Constants and Constructor
    public const string OnlySignInMethodMessage =
        "Google is the only way to sign in to this account, so it cannot be disconnected. Add a password first: log out, then choose \"Forgot password?\" in the login form.";
    public const string NotConnectedMessage = "No Google account is connected to this account.";
    public const string WrongConfirmationMessage = "The password or code is wrong, or the code has expired or was already used.";
    public const string PasswordNeededMessage = "This account has a password. Confirm your identity with it.";

    private const string GooglePage = "/account/google";
    private const string MfaPage = "/account/mfa";
    private const string DeletePage = "/account/delete";

    private readonly IUserRepository _userRepository;
    private readonly IGoogleIdentityProvider _google;
    private readonly ITicketProtector _ticketProtector;
    private readonly IGoogleTicketRepository _ticketRepository;
    private readonly IIdentityConfirmationService _confirmationService;
    private readonly IUserCodeService _codeService;
    private readonly IGoogleLinker _linker;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly IEmailQueue _emailQueue;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;

    public GoogleAccountService(
        IUserRepository userRepository,
        IGoogleIdentityProvider google,
        ITicketProtector ticketProtector,
        IGoogleTicketRepository ticketRepository,
        IIdentityConfirmationService confirmationService,
        IUserCodeService codeService,
        IGoogleLinker linker,
        IJwtTokenGenerator jwtTokenGenerator,
        IEmailQueue emailQueue,
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService)
    {
        _userRepository = userRepository;
        _google = google;
        _ticketProtector = ticketProtector;
        _ticketRepository = ticketRepository;
        _confirmationService = confirmationService;
        _codeService = codeService;
        _linker = linker;
        _jwtTokenGenerator = jwtTokenGenerator;
        _emailQueue = emailQueue;
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
    }
    #endregion

    #region Connecting
    public async Task<GoogleStart> StartConnectAsync(int userId)
    {
        var user = await FindUserAsync(userId);
        EnsureNotConnected(user);
        return await StartAsync(GoogleFlowTicket.Create(GooglePurpose.Connect, GooglePage, user.Id, user.SessionVersion));
    }

    public async Task<string> ConnectAsync(int userId, string? stepValue, IdentityConfirmation confirmation)
    {
        var user = await FindUserAsync(userId);
        EnsureNotConnected(user);

        var step = _ticketProtector.Unprotect<GoogleStepTicket>(stepValue);
        if (step?.Step != GoogleStep.Connect || step.UserId != user.Id || step.SessionVersion != user.SessionVersion)
            throw new InvalidOperationException(GoogleSignInService.ExpiredMessage);

        await ConfirmAsync(user, IdentityAction.GoogleConnect, confirmation);
        if (!await _ticketRepository.TryUseAsync(step.Id, step.ExpiresAt))
            throw new InvalidOperationException(GoogleSignInService.ExpiredMessage);

        await _linker.ConnectAsync(user, step.Identity!.Subject);
        return _jwtTokenGenerator.GenerateToken(user);
    }
    #endregion

    #region Disconnecting
    public async Task<string> DisconnectAsync(int userId, IdentityConfirmation confirmation)
    {
        var user = await FindUserAsync(userId);
        EnsureCanDisconnect(user);
        await ConfirmAsync(user, IdentityAction.GoogleDisconnect, confirmation);

        user.GoogleSubject = null;
        user.GoogleConnectedAt = null;
        // Signs out the other sessions. Two simultaneous requests cannot both save the same new number.
        user.SessionVersion++;
        await _auditLogRepository.AddAsync(AccountAudit.Entry(user, AuditAction.GoogleDisconnected, _currentUserService.IpAddress));
        if (await _userRepository.TrySaveChangesAsync() != SaveResult.Saved)
            throw new InvalidOperationException(GoogleLinker.ChangedMessage);

        _emailQueue.Enqueue(new QueuedEmail(user.Email, GoogleChangedEmail.Subject(isConnected: false),
            GoogleChangedEmail.BuildHtml(isConnected: false, user.Name)));
        return _jwtTokenGenerator.GenerateToken(user);
    }
    #endregion

    #region Confirmation
    public async Task<MessageResponseDTO> SendCodeAsync(int userId, IdentityAction action)
    {
        var user = await FindUserAsync(userId);
        var isConnecting = action == IdentityAction.GoogleConnect;
        if (isConnecting)
            EnsureNotConnected(user);
        else
            EnsureCanDisconnect(user);
        if (user.MfaEnabledAt != null)
            throw new InvalidOperationException("Use a code from your authenticator app, or a recovery code.");

        var code = await _codeService.IssueAsync(user, isConnecting ? UserCodePurpose.GoogleConnect : UserCodePurpose.GoogleDisconnect)
            ?? throw new TooManyAttemptsException(UserCodeService.LimitMessage);

        _emailQueue.Enqueue(new QueuedEmail(user.Email, GoogleCodeEmail.Subject(isConnecting),
            GoogleCodeEmail.BuildHtml(isConnecting, user.Name, code, UserCodeService.CodeValidityMinutes)));
        return new MessageResponseDTO { Message = "We have sent a code to your email address." };
    }

    public async Task<GoogleStart> StartConfirmationAsync(int userId, IdentityAction action)
    {
        var user = await FindUserAsync(userId);
        if (user.PasswordHash != null)
            throw new InvalidOperationException(PasswordNeededMessage);

        var returnPath = action switch
        {
            IdentityAction.MfaSetup or IdentityAction.MfaReplaceApp or IdentityAction.MfaNewRecoveryCodes or IdentityAction.MfaDisable => MfaPage,
            IdentityAction.AccountDelete => DeletePage,
            _ => throw new InvalidOperationException("This action needs a password.")
        };
        return await StartAsync(
            GoogleFlowTicket.Create(GooglePurpose.Confirm, returnPath, user.Id, user.SessionVersion, action), user.GoogleSubject);
    }

    private async Task ConfirmAsync(User user, IdentityAction action, IdentityConfirmation confirmation)
    {
        if (!await _confirmationService.ConfirmAsync(user, action, confirmation))
            throw new InvalidOperationException(WrongConfirmationMessage);
    }
    #endregion

    #region Helpers
    private async Task<GoogleStart> StartAsync(GoogleFlowTicket flow, string? subject = null)
    {
        var url = await _google.CreateAuthorizationUrlAsync(flow.State, flow.Nonce, flow.CodeVerifier, subject)
            ?? throw new InvalidOperationException(GoogleSignInService.UnavailableMessage);
        return new GoogleStart(url, _ticketProtector.Protect(flow));
    }

    private async Task<User> FindUserAsync(int userId) =>
        await _userRepository.FindByIdAsync(userId) ?? throw new KeyNotFoundException("The account no longer exists.");

    private static void EnsureNotConnected(User user)
    {
        if (user.GoogleSubject != null)
            throw new InvalidOperationException(GoogleLinker.AlreadyConnectedMessage);
    }

    private static void EnsureCanDisconnect(User user)
    {
        if (user.GoogleSubject == null)
            throw new InvalidOperationException(NotConnectedMessage);
        if (user.PasswordHash == null)
            throw new InvalidOperationException(OnlySignInMethodMessage);
    }
    #endregion
}
