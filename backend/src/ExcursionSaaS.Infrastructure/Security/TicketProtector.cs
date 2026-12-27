using ExcursionSaaS.Application.Interfaces.Security;
using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ExcursionSaaS.Infrastructure.Security
{
    /// <summary>
    /// AES-256-GCM. Each kind of ticket has its own key, derived from Jwt:Key, so every API instance can read it and
    /// no token or ticket can be used as another one. Format: nonce (12), tag (16), encrypted JSON, in base64url.
    /// </summary>
    public class TicketProtector : ITicketProtector
    {
        #region Constants and Constructor
        private const int KeyLength = 32;
        private static readonly int NonceLength = AesGcm.NonceByteSizes.MaxSize;
        private static readonly int TagLength = AesGcm.TagByteSizes.MaxSize;

        private readonly byte[] _masterKey;

        public TicketProtector(IConfiguration configuration)
        {
            _masterKey = Encoding.UTF8.GetBytes(configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is not configured."));
        }
        #endregion

        #region Tickets
        public string Protect<T>(T ticket) where T : class, ITicket
        {
            var content = JsonSerializer.SerializeToUtf8Bytes(ticket);
            var data = new byte[NonceLength + TagLength + content.Length];
            var nonce = data.AsSpan(0, NonceLength);
            RandomNumberGenerator.Fill(nonce);

            using var aes = CreateCipher<T>();
            aes.Encrypt(nonce, content, data.AsSpan(NonceLength + TagLength), data.AsSpan(NonceLength, TagLength));
            return System.Buffers.Text.Base64Url.EncodeToString(data);
        }

        public T? Unprotect<T>(string? value) where T : class, ITicket
        {
            if (string.IsNullOrEmpty(value))
                return null;

            try
            {
                var data = System.Buffers.Text.Base64Url.DecodeFromChars(value);
                if (data.Length <= NonceLength + TagLength)
                    return null;

                var content = new byte[data.Length - NonceLength - TagLength];
                using var aes = CreateCipher<T>();
                aes.Decrypt(data.AsSpan(0, NonceLength), data.AsSpan(NonceLength + TagLength), data.AsSpan(NonceLength, TagLength), content);

                var ticket = JsonSerializer.Deserialize<T>(content);
                return ticket?.ExpiresAt > DateTime.UtcNow ? ticket : null;
            }
            catch (Exception exception) when (exception is FormatException or CryptographicException or JsonException)
            {
                return null;
            }
        }

        private AesGcm CreateCipher<T>() where T : ITicket =>
            new(HKDF.DeriveKey(HashAlgorithmName.SHA256, _masterKey, KeyLength, info: Encoding.UTF8.GetBytes($"voyra-ticket:{T.Purpose}")), TagLength);
        #endregion
    }
}
