using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Application.Services;

namespace ExcursionSaaS.API.Extensions;

/// <summary>The session cookie, and the short-lived cookies between the steps of a login or a return from Google.</summary>
public static class AuthCookies
{
    public const string Session = "authToken";
    public const string Mfa = "mfaToken";
    /// <summary>A correct login to a deleted account. It only allows restoring the account.</summary>
    public const string Restore = "restoreToken";
    private const string MfaPath = "/api/Auth";

    /// <summary>A started Google sign-in. The only cookie that is not Strict, because it must return from Google.</summary>
    public const string GoogleFlow = "googleFlow";
    /// <summary>What happens after the return from Google.</summary>
    public const string GoogleStep = "googleStep";
    /// <summary>A Google confirmation for one action.</summary>
    public const string GoogleProof = "googleProof";
    private const string GoogleFlowPath = "/api/Auth/google";
    private const string GoogleStepPath = "/api";
    private const string GoogleProofPath = "/api/Account";

    public static void SetSession(HttpResponse response, IConfiguration configuration, string token)
    {
        var expirationText = configuration["Jwt:ExpirationMinutes"];
        var expirationMinutes = int.TryParse(expirationText, out var minutes) && minutes > 0 ? minutes : 60;
        response.Cookies.Append(Session, token, CreateOptions(expirationMinutes));
    }

    public static void SetMfa(HttpResponse response, string token)
    {
        var options = CreateOptions(IMfaTokenService.ValidityMinutes);
        options.Path = MfaPath;
        response.Cookies.Append(Mfa, token, options);
    }

    public static void SetRestore(HttpResponse response, string token)
    {
        var options = CreateOptions(AccountRestoreTicket.ValidityMinutes);
        options.Path = MfaPath;
        response.Cookies.Append(Restore, token, options);
    }

    public static void ClearRestore(HttpResponse response) =>
        response.Cookies.Delete(Restore, new CookieOptions { Path = MfaPath });

    public static void Clear(HttpResponse response)
    {
        response.Cookies.Delete(Session);
        ClearMfa(response);
        ClearRestore(response);
        ClearGoogleStep(response);
        ClearGoogleProof(response);
    }

    public static void ClearMfa(HttpResponse response) =>
        response.Cookies.Delete(Mfa, new CookieOptions { Path = MfaPath });

    public static void SetGoogleFlow(HttpResponse response, string flow)
    {
        var options = CreateOptions(GoogleFlowTicket.ValidityMinutes);
        options.Path = GoogleFlowPath;
        options.SameSite = SameSiteMode.Lax;
        response.Cookies.Append(GoogleFlow, flow, options);
    }

    public static void SetGoogleStep(HttpResponse response, string step)
    {
        var options = CreateOptions(GoogleStepTicket.ValidityMinutes);
        options.Path = GoogleStepPath;
        response.Cookies.Append(GoogleStep, step, options);
    }

    public static void SetGoogleProof(HttpResponse response, string proof)
    {
        var options = CreateOptions(GoogleProofTicket.ValidityMinutes);
        options.Path = GoogleProofPath;
        response.Cookies.Append(GoogleProof, proof, options);
    }

    public static void ClearGoogleFlow(HttpResponse response) =>
        response.Cookies.Delete(GoogleFlow, new CookieOptions { Path = GoogleFlowPath });

    public static void ClearGoogleStep(HttpResponse response) =>
        response.Cookies.Delete(GoogleStep, new CookieOptions { Path = GoogleStepPath });

    public static void ClearGoogleProof(HttpResponse response) =>
        response.Cookies.Delete(GoogleProof, new CookieOptions { Path = GoogleProofPath });

    private static CookieOptions CreateOptions(int validityMinutes) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Expires = DateTime.UtcNow.AddMinutes(validityMinutes)
    };
}
