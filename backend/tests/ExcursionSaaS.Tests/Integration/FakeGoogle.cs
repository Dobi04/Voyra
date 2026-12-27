using ExcursionSaaS.Infrastructure.Security;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;

namespace ExcursionSaaS.Tests.Integration;

public sealed record GoogleProfile(string Subject, string Email, string? Name = "Ana", string? Surname = "Anić")
{
    public static GoogleProfile New() => new(RandomNumberGenerator.GetString("0123456789", 21), $"{$"g{Guid.NewGuid():N}"[..20]}@example.test");
}

/// <summary>
/// An OpenID provider with its own key, used in place of the connection to Google. It is as strict as Google: a code
/// works once, and only with the right client, address and PKCE verifier. Nothing in the API can switch to it.
/// </summary>
public sealed class FakeGoogle : HttpMessageHandler
{
    #region Settings
    public const string ClientId = "test-client.apps.googleusercontent.com";
    public const string ClientSecret = "test-client-secret";
    public const string RedirectUri = "https://localhost" + GoogleSettings.CallbackPath;

    private readonly RsaSecurityKey _key = CreateKey();
    private readonly ConcurrentDictionary<string, Grant> _grants = new();

    public string AuthorizationEndpoint { get; init; } = "https://accounts.google.com/o/oauth2/v2/auth";
    public int TokenRequests => _tokenRequests;
    private int _tokenRequests;

    private sealed record Grant(GoogleProfile Profile, string Nonce, string Challenge, string RedirectUri, Action<SecurityTokenDescriptor>? Change);

    public static RsaSecurityKey CreateKey() => new(RSA.Create(2048)) { KeyId = Guid.NewGuid().ToString("N") };
    #endregion

    #region Google Page
    /// <summary>The user chooses an account. Returns the address that Google sends the browser to.</summary>
    /// <param name="change">Makes the ID token wrong.</param>
    public string Approve(string authorizationUrl, GoogleProfile profile, Action<SecurityTokenDescriptor>? change = null)
    {
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(authorizationUrl).Query);
        var code = $"4/{Guid.NewGuid():N}";
        _grants[code] = new Grant(profile, query["nonce"]!, query["code_challenge"]!, query["redirect_uri"]!, change);
        return $"{new Uri(query["redirect_uri"]!).AbsolutePath}?state={query["state"]}&code={Uri.EscapeDataString(code)}&scope=openid";
    }
    #endregion

    #region Requests from the API
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        request.RequestUri!.AbsoluteUri switch
        {
            "https://accounts.google.com/.well-known/openid-configuration" => Json(HttpStatusCode.OK, new Dictionary<string, object>
            {
                ["issuer"] = "https://accounts.google.com",
                ["authorization_endpoint"] = AuthorizationEndpoint,
                ["token_endpoint"] = "https://oauth2.googleapis.com/token",
                ["jwks_uri"] = "https://www.googleapis.com/oauth2/v3/certs",
                ["id_token_signing_alg_values_supported"] = new[] { "RS256" }
            }),
            "https://www.googleapis.com/oauth2/v3/certs" => Json(HttpStatusCode.OK, new { keys = new[] { PublicKey() } }),
            "https://oauth2.googleapis.com/token" => await ExchangeAsync(request, cancellationToken),
            var address => throw new HttpRequestException($"Unexpected request to {address}")
        };

    private async Task<HttpResponseMessage> ExchangeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _tokenRequests);
        var form = System.Web.HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
        if (form["client_id"] != ClientId || form["client_secret"] != ClientSecret)
            return Json(HttpStatusCode.Unauthorized, new { error = "invalid_client" });

        var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"] ?? "")));
        if (form["grant_type"] != "authorization_code" || !_grants.TryRemove(form["code"] ?? "", out var grant)
            || grant.Challenge != challenge || grant.RedirectUri != form["redirect_uri"])
            return Json(HttpStatusCode.BadRequest, new { error = "invalid_grant" });

        var claims = new Dictionary<string, object>
        {
            ["sub"] = grant.Profile.Subject, ["email"] = grant.Profile.Email, ["email_verified"] = true, ["azp"] = ClientId, ["nonce"] = grant.Nonce
        };
        if (grant.Profile.Name != null) claims["given_name"] = grant.Profile.Name;
        if (grant.Profile.Surname != null) claims["family_name"] = grant.Profile.Surname;

        var token = new SecurityTokenDescriptor
        {
            Issuer = "https://accounts.google.com", Audience = ClientId, IssuedAt = DateTime.UtcNow, NotBefore = DateTime.UtcNow.AddHours(-2),
            Expires = DateTime.UtcNow.AddHours(1), Claims = claims, SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256)
        };
        grant.Change?.Invoke(token);
        return Json(HttpStatusCode.OK, new { access_token = "unused", token_type = "Bearer", id_token = new JsonWebTokenHandler().CreateToken(token) });
    }

    private object PublicKey()
    {
        var parameters = _key.Rsa.ExportParameters(includePrivateParameters: false);
        return new { kty = "RSA", use = "sig", alg = "RS256", kid = _key.KeyId, n = Base64UrlEncoder.Encode(parameters.Modulus), e = Base64UrlEncoder.Encode(parameters.Exponent) };
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object body) => new(status) { Content = JsonContent.Create(body) };
    #endregion
}
