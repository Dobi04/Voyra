using ExcursionSaaS.Application.Interfaces.Security;

namespace ExcursionSaaS.API.Extensions;

/// <summary>The session cookie, and the short-lived cookie between the two steps of a login.</summary>
public static class AuthCookies
{
    public const string Session = "authToken";
    public const string Mfa = "mfaToken";
    private const string MfaPath = "/api/Auth";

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

    public static void Clear(HttpResponse response)
    {
        response.Cookies.Delete(Session);
        ClearMfa(response);
    }

    public static void ClearMfa(HttpResponse response) =>
        response.Cookies.Delete(Mfa, new CookieOptions { Path = MfaPath });

    private static CookieOptions CreateOptions(int validityMinutes) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Expires = DateTime.UtcNow.AddMinutes(validityMinutes)
    };
}
