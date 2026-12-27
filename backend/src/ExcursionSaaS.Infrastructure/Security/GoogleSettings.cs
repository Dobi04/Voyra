using Microsoft.Extensions.Configuration;

namespace ExcursionSaaS.Infrastructure.Security
{
    public sealed record GoogleSettings(string ClientId, string ClientSecret, string RedirectUri)
    {
        public const string CallbackPath = "/api/Auth/google/callback";

        private const string ClientIdKey = "Google:ClientId";
        private const string ClientSecretKey = "Google:ClientSecret";
        private const string RedirectUriKey = "Google:RedirectUri";

        /// <summary>Null when nothing is configured. A partial configuration is a mistake, so it stops the start.</summary>
        public static GoogleSettings? Read(IConfiguration configuration)
        {
            var values = new[] { ClientIdKey, ClientSecretKey, RedirectUriKey }
                .Select(key => (Key: key, Value: configuration[key]?.Trim() ?? string.Empty))
                .ToList();
            var missing = values.Where(setting => setting.Value.Length == 0).Select(setting => setting.Key).ToList();
            if (missing.Count == values.Count)
                return null;
            if (missing.Count > 0)
                throw new InvalidOperationException($"Google sign-in is only partly configured. Missing: {string.Join(", ", missing)}. Set all of them, or none.");

            var settings = new GoogleSettings(values[0].Value, values[1].Value, values[2].Value);
            if (!IsValidRedirectUri(settings.RedirectUri))
                throw new InvalidOperationException($"{RedirectUriKey} must be the public address of the frontend followed by {CallbackPath}, with HTTPS except on localhost.");
            return settings;
        }

        private static bool IsValidRedirectUri(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
            && uri.PathAndQuery == CallbackPath
            && uri.Fragment.Length == 0
            && uri.UserInfo.Length == 0;
    }
}
