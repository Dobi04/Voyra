using ExcursionSaaS.Application.Interfaces.Communication;
using Microsoft.Extensions.Configuration;

namespace ExcursionSaaS.Infrastructure.Communication
{
    /// <summary>Uses only the configured address, never the Host header, which a client can choose.</summary>
    public class AppLinks : IAppLinks
    {
        private const string Setting = "App:PublicUrl";
        private readonly string? _baseUrl;

        public AppLinks(IConfiguration configuration)
        {
            var value = configuration[Setting]?.Trim();
            if (string.IsNullOrEmpty(value))
                return;

            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                throw new InvalidOperationException($"{Setting} must be an address such as https://voyra.example, or empty.");
            _baseUrl = value.TrimEnd('/');
        }

        public string? To(string path) => _baseUrl == null ? null : _baseUrl + path;
    }
}
