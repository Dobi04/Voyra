using ExcursionSaaS.Application.Interfaces.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Text.RegularExpressions;

namespace ExcursionSaaS.Infrastructure.Storage
{
    public partial class LocalLogoStorage : ILogoStorage
    {
        #region Constructor
        private const string UrlPrefix = "/api/uploads/logos/";
        private readonly IConfiguration _configuration;
        private readonly ILogger<LocalLogoStorage> _logger;

        public LocalLogoStorage(IConfiguration configuration, ILogger<LocalLogoStorage> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }
        #endregion

        #region StorageOperations
        public async Task<string> SaveAsync(Stream content, string extension, CancellationToken cancellationToken)
        {
            var folder = GetFolder();
            Directory.CreateDirectory(folder);

            var fileName = $"{Guid.NewGuid():N}{extension}";
            await using var file = new FileStream(Path.Combine(folder, fileName), FileMode.CreateNew, FileAccess.Write);
            await content.CopyToAsync(file, cancellationToken);

            return $"{UrlPrefix}{fileName}";
        }

        public void Delete(string url)
        {
            // The URL comes from a client, so only a name that SaveAsync could have created may reach the disk.
            if (!url.StartsWith(UrlPrefix, StringComparison.Ordinal) || !FileName().IsMatch(url[UrlPrefix.Length..]))
                return;
            try
            {
                File.Delete(Path.Combine(GetFolder(), url[UrlPrefix.Length..]));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(exception, "The unused logo {Url} could not be deleted. Delete the file manually.", url);
            }
        }

        private string GetFolder() => Path.Combine(
            _configuration["Uploads:Path"] ?? throw new InvalidOperationException("Uploads:Path is not configured."), "logos");

        [GeneratedRegex(@"\A[0-9a-f]{32}\.[a-z]+\z")]
        private static partial Regex FileName();
        #endregion
    }
}
