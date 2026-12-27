using ExcursionSaaS.Application.Interfaces.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;

namespace ExcursionSaaS.Infrastructure.Security
{
    /// <summary>
    /// AES-256-GCM. The user ID is authenticated with the data, so a secret copied to another user cannot be decrypted.
    /// Format: version (1 byte), nonce (12), tag (16), encrypted secret.
    /// </summary>
    public class SecretProtector : ISecretProtector
    {
        #region Constants and Constructor
        public const string KeySetting = "Mfa:EncryptionKey";

        private const int KeyLength = 32;
        private const byte FormatVersion = 1;
        private const int HeaderLength = 1;
        private static readonly int NonceLength = AesGcm.NonceByteSizes.MaxSize;
        private static readonly int TagLength = AesGcm.TagByteSizes.MaxSize;

        private readonly byte[] _key;
        private readonly ILogger<SecretProtector> _logger;

        public SecretProtector(IConfiguration configuration, ILogger<SecretProtector> logger)
        {
            _key = ReadKey(configuration[KeySetting]);
            _logger = logger;
        }

        private static byte[] ReadKey(string? value)
        {
            var key = new byte[KeyLength];
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"{KeySetting} is not configured.");
            if (!Convert.TryFromBase64String(value.Trim(), key, out var length) || length != KeyLength)
                throw new InvalidOperationException($"{KeySetting} must be {KeyLength} random bytes in base64. Create it with: openssl rand -base64 {KeyLength}");
            return key;
        }
        #endregion

        #region Encryption
        public byte[] Protect(byte[] secret, int userId)
        {
            var data = new byte[HeaderLength + NonceLength + TagLength + secret.Length];
            data[0] = FormatVersion;
            var nonce = data.AsSpan(HeaderLength, NonceLength);
            var tag = data.AsSpan(HeaderLength + NonceLength, TagLength);
            RandomNumberGenerator.Fill(nonce);

            using var aes = new AesGcm(_key, TagLength);
            aes.Encrypt(nonce, secret, data.AsSpan(HeaderLength + NonceLength + TagLength), tag, GetAssociatedData(userId));
            return data;
        }

        public byte[]? Unprotect(byte[] data, int userId)
        {
            var secretStart = HeaderLength + NonceLength + TagLength;
            if (data.Length > secretStart && data[0] == FormatVersion)
            {
                try
                {
                    var secret = new byte[data.Length - secretStart];
                    using var aes = new AesGcm(_key, TagLength);
                    aes.Decrypt(data.AsSpan(HeaderLength, NonceLength), data.AsSpan(secretStart),
                        data.AsSpan(HeaderLength + NonceLength, TagLength), secret, GetAssociatedData(userId));
                    return secret;
                }
                catch (AuthenticationTagMismatchException)
                {
                    // Reported below, without the data.
                }
            }

            _logger.LogError("The MFA secret of user {UserId} cannot be decrypted. Check whether {Setting} has changed.", userId, KeySetting);
            return null;
        }

        private static byte[] GetAssociatedData(int userId) => Encoding.UTF8.GetBytes($"voyra-mfa:v{FormatVersion}:user:{userId}");
        #endregion
    }
}
