namespace ExcursionSaaS.Application.Interfaces.Security;

/// <summary>What a valid ID token says about the Google account. Subject is its only permanent identifier.</summary>
public sealed record GoogleIdentity(string Subject, string Email, bool IsEmailVerified, string? Name, string? Surname);

/// <summary>OpenID Connect with Google: the authorization code flow with state, nonce and PKCE.</summary>
public interface IGoogleIdentityProvider
{
    /// <summary>False when Google sign-in is not configured.</summary>
    bool IsEnabled { get; }

    /// <summary>The Google page that asks the user to choose an account. Null when Google cannot be reached.</summary>
    /// <param name="subject">The account that Google should suggest, if it is known.</param>
    Task<string?> CreateAuthorizationUrlAsync(string state, string nonce, string codeVerifier, string? subject = null);

    /// <summary>
    /// Exchanges the code for an ID token and checks its signature, issuer, audience, expiry and nonce. The tokens
    /// are not kept. Returns null when anything is wrong; the reason is only in the log.
    /// </summary>
    Task<GoogleIdentity?> RedeemCodeAsync(string code, string codeVerifier, string nonce);
}
