using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.GoogleDTOs;

namespace ExcursionSaaS.Application.Interfaces.Authentication;

/// <summary>The Google page to open, and the content of the cookie that must come back with the answer.</summary>
public sealed record GoogleStart(string Url, string Flow);

/// <summary>What Google sent to the callback address.</summary>
public sealed record GoogleCallback(string? State, string? Code, string? Error);

/// <summary>The cookies to create after the return from Google. Step is always present and says what happens next.</summary>
public sealed record GoogleReturn(string Step, string? SessionToken = null, string? MfaToken = null, string? Proof = null, string? RestoreToken = null);

/// <summary>Signing in and registering with Google, and the return from Google for every purpose.</summary>
public interface IGoogleSignInService
{
    Task<GoogleStart> StartAsync(string? returnPath);

    /// <summary>Never throws because of what the browser or Google sent. The step then contains the error.</summary>
    Task<GoogleReturn> CompleteAsync(string? flow, GoogleCallback callback);

    Task<GoogleResultDTO> GetResultAsync(string? step);

    /// <summary>Creates the account of a new user, with the chosen username.</summary>
    Task<AuthResponseDTO> RegisterAsync(string? step, GoogleRegistrationDTO dto);

    /// <summary>Connects Google to the account with the same email, after its password. With MFA, only after the second step.</summary>
    Task<AuthResponseDTO> LinkAsync(string? step, GoogleLinkDTO dto);
}
