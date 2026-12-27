using ExcursionSaaS.Application.DTOs.GoogleDTOs;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Enums.Users;
using System.Security.Cryptography;

namespace ExcursionSaaS.Application.Services;

public enum GooglePurpose
{
    SignIn,
    Connect,
    Confirm
}

/// <summary>A Google sign-in that has started. The return from Google is accepted only together with it.</summary>
/// <param name="UserId">With SessionVersion, the signed-in user who started it. Empty for SignIn.</param>
public sealed record GoogleFlowTicket(
    string Id, DateTime ExpiresAt, GooglePurpose Reason, string State, string Nonce, string CodeVerifier, string ReturnPath,
    int? UserId = null, int? SessionVersion = null, IdentityAction? Action = null) : ITicket
{
    public const int ValidityMinutes = 10;
    public static string Purpose => "google-flow";

    public static GoogleFlowTicket Create(GooglePurpose reason, string returnPath, int? userId = null, int? sessionVersion = null, IdentityAction? action = null) =>
        new(GoogleTickets.NewId(), DateTime.UtcNow.AddMinutes(ValidityMinutes), reason,
            GoogleTickets.NewSecret(), GoogleTickets.NewSecret(), GoogleTickets.NewSecret(), returnPath, userId, sessionVersion, action);
}

/// <summary>What happens after the return from Google. The identity in it has already been checked.</summary>
public sealed record GoogleStepTicket(
    string Id, DateTime ExpiresAt, GoogleStep Step, string ReturnPath, string? Message = null, GoogleIdentity? Identity = null,
    int? UserId = null, int? SessionVersion = null, IdentityAction? Action = null) : ITicket
{
    public const int ValidityMinutes = 10;
    public static string Purpose => "google-step";

    public static GoogleStepTicket Create(GoogleStep step, string returnPath) =>
        new(GoogleTickets.NewId(), DateTime.UtcNow.AddMinutes(ValidityMinutes), step, returnPath);
}

/// <summary>A new Google sign-in that confirms one action of one user.</summary>
public sealed record GoogleProofTicket(
    string Id, DateTime ExpiresAt, int UserId, int SessionVersion, string Subject, IdentityAction Action) : ITicket
{
    public const int ValidityMinutes = 5;
    public static string Purpose => "google-proof";

    public static GoogleProofTicket Create(int userId, int sessionVersion, string subject, IdentityAction action) =>
        new(GoogleTickets.NewId(), DateTime.UtcNow.AddMinutes(ValidityMinutes), userId, sessionVersion, subject, action);
}

internal static class GoogleTickets
{
    private const int IdLength = 32;
    // PKCE allows 43 to 128 characters.
    private const int SecretLength = 64;
    private const string SecretAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    public static string NewId() => RandomNumberGenerator.GetHexString(IdLength);

    public static string NewSecret() => RandomNumberGenerator.GetString(SecretAlphabet, SecretLength);
}
