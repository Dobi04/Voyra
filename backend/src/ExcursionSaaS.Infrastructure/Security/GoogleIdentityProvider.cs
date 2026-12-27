using ExcursionSaaS.Application.Interfaces.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ExcursionSaaS.Infrastructure.Security
{
    /// <summary>The connection to Google. Only tests replace it, because the address of Google is not a setting.</summary>
    public sealed class GoogleBackchannel(HttpMessageHandler handler) : IDisposable
    {
        private const int TimeoutSeconds = 10;

        public HttpClient Client { get; } = new(handler) { Timeout = TimeSpan.FromSeconds(TimeoutSeconds) };

        public void Dispose() => Client.Dispose();
    }

    public class GoogleIdentityProvider : IGoogleIdentityProvider
    {
        #region Constants and Constructor
        private const string Issuer = "https://accounts.google.com";
        private const string MetadataAddress = $"{Issuer}/.well-known/openid-configuration";
        private const string Scope = "openid email profile";
        private const int MaxSubjectLength = 255;

        private readonly GoogleSettings? _settings;
        private readonly HttpClient _client;
        private readonly ConfigurationManager<OpenIdConnectConfiguration> _metadata;
        private readonly ILogger<GoogleIdentityProvider> _logger;

        public GoogleIdentityProvider(IConfiguration configuration, GoogleBackchannel backchannel, ILogger<GoogleIdentityProvider> logger)
        {
            _settings = GoogleSettings.Read(configuration);
            _client = backchannel.Client;
            // Keeps the addresses and signing keys of Google, and loads them again when the keys change.
            _metadata = new ConfigurationManager<OpenIdConnectConfiguration>(
                MetadataAddress, new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever(_client) { RequireHttps = true });
            _logger = logger;
        }
        #endregion

        #region Public Methods
        public bool IsEnabled => _settings != null;

        public async Task<string?> CreateAuthorizationUrlAsync(string state, string nonce, string codeVerifier, string? subject = null)
        {
            if (_settings == null || await GetMetadataAsync() is not { } metadata)
                return null;

            var parameters = new Dictionary<string, string>
            {
                ["client_id"] = _settings.ClientId,
                ["redirect_uri"] = _settings.RedirectUri,
                ["response_type"] = "code",
                ["scope"] = Scope,
                ["state"] = state,
                ["nonce"] = nonce,
                ["code_challenge"] = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier))),
                ["code_challenge_method"] = "S256",
                // Google documents no way to ask for the password again. This only makes the user choose an account.
                ["prompt"] = "select_account"
            };
            if (subject != null)
                parameters["login_hint"] = subject;

            return $"{metadata.AuthorizationEndpoint}?{string.Join('&', parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"))}";
        }

        public async Task<GoogleIdentity?> RedeemCodeAsync(string code, string codeVerifier, string nonce)
        {
            if (_settings == null || await GetMetadataAsync() is not { } metadata)
                return null;

            var idToken = await RequestIdTokenAsync(metadata.TokenEndpoint, code, codeVerifier);
            return idToken == null ? null : await ReadIdTokenAsync(idToken, nonce);
        }
        #endregion

        #region Requests to Google
        private async Task<OpenIdConnectConfiguration?> GetMetadataAsync()
        {
            try
            {
                return await _metadata.GetConfigurationAsync(CancellationToken.None);
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or HttpRequestException or OperationCanceledException)
            {
                _logger.LogError(exception, "The OpenID Connect configuration of Google could not be loaded.");
                return null;
            }
        }

        private async Task<string?> RequestIdTokenAsync(string endpoint, string code, string codeVerifier)
        {
            try
            {
                using var content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["code"] = code,
                    ["redirect_uri"] = _settings!.RedirectUri,
                    ["client_id"] = _settings.ClientId,
                    ["client_secret"] = _settings.ClientSecret,
                    ["code_verifier"] = codeVerifier
                });
                using var response = await _client.PostAsync(endpoint, content);
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

                if (response.IsSuccessStatusCode)
                    return GetText(body, "id_token");

                // Only the error code, such as invalid_client. The rest of the answer could repeat what was sent.
                _logger.LogWarning("Google refused the authorization code with status {Status}: {Error}",
                    (int)response.StatusCode, ToLogText(GetText(body, "error")));
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException)
            {
                _logger.LogError("The request for a Google ID token failed: {Reason}", exception.GetType().Name);
            }
            return null;
        }

        private static string? GetText(JsonDocument body, string name) =>
            body.RootElement.ValueKind == JsonValueKind.Object
            && body.RootElement.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static string ToLogText(string? error) =>
            error is { Length: > 0 and <= 50 } && error.All(c => char.IsAsciiLetterLower(c) || c == '_') ? error : "unknown error";
        #endregion

        #region ID Token
        private async Task<GoogleIdentity?> ReadIdTokenAsync(string idToken, string nonce)
        {
            var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(idToken, new TokenValidationParameters
            {
                // Google documents both forms. The keys come from the configuration, which is loaded again for an unknown key.
                ValidIssuers = [Issuer, "accounts.google.com"],
                ValidAudience = _settings!.ClientId,
                ConfigurationManager = _metadata,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.FromMinutes(1)
            });
            if (!result.IsValid)
                return Refuse(result.Exception?.GetType().Name ?? "invalid token");

            var claims = result.Claims;
            string? Text(string name) => claims.TryGetValue(name, out var value) ? value as string : null;

            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Text("nonce") ?? string.Empty), Encoding.UTF8.GetBytes(nonce)))
                return Refuse("wrong nonce");
            // Names the application that asked for the token, when that is not clear from the audience.
            if (Text("azp") is { } authorizedParty && authorizedParty != _settings.ClientId)
                return Refuse("wrong azp");

            var subject = Text("sub");
            if (string.IsNullOrEmpty(subject) || subject.Length > MaxSubjectLength || !subject.All(char.IsAscii))
                return Refuse("wrong sub");

            // Google documents the value as a boolean, but its example shows a text.
            var isEmailVerified = claims.TryGetValue("email_verified", out var verified)
                && (verified is true || verified is string text && text.Equals("true", StringComparison.OrdinalIgnoreCase));

            return new GoogleIdentity(subject, Text("email") ?? string.Empty, isEmailVerified, Text("given_name"), Text("family_name"));
        }

        private GoogleIdentity? Refuse(string reason)
        {
            _logger.LogWarning("A Google ID token was refused: {Reason}", reason);
            return null;
        }
        #endregion
    }
}
