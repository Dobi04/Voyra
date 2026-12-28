namespace ExcursionSaaS.Application.Interfaces.Security;

public interface ISessionValidator
{
    /// <summary>The token claim that holds the user's session version.</summary>
    const string VersionClaim = "session_version";

    /// <summary>False when the account no longer exists, is deactivated, or its sessions were revoked after the token was issued.</summary>
    Task<bool> IsValidAsync(string? userId, string? sessionVersion);
}
