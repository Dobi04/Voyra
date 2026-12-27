using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Interfaces.Authentication;

/// <summary>Google on the account of a signed-in user.</summary>
public interface IGoogleAccountService
{
    Task<GoogleStart> StartConnectAsync(int userId);
    Task<MessageResponseDTO> SendCodeAsync(int userId, IdentityAction action);

    /// <summary>Returns a new session token, because the other sessions are signed out.</summary>
    Task<string> ConnectAsync(int userId, string? step, IdentityConfirmation confirmation);

    /// <inheritdoc cref="ConnectAsync"/>
    Task<string> DisconnectAsync(int userId, IdentityConfirmation confirmation);

    /// <summary>Asks for a new Google sign-in that confirms one action of an account without a password.</summary>
    Task<GoogleStart> StartConfirmationAsync(int userId, IdentityAction action);
}

/// <summary>The last step of every way to connect Google. The caller has already confirmed the user's identity.</summary>
public interface IGoogleLinker
{
    /// <summary>Connects the account, signs out its sessions, writes to the audit log and sends an email.</summary>
    /// <exception cref="InvalidOperationException">Either account is already connected, or has just changed.</exception>
    Task ConnectAsync(User user, string subject);
}
