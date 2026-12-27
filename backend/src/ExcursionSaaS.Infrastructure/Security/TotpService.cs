using ExcursionSaaS.Application.Interfaces.Security;
using OtpNet;

namespace ExcursionSaaS.Infrastructure.Security
{
    /// <summary>
    /// SHA-1, 6 digits and 30 seconds, because some authenticator apps ignore other settings. SHA-1 is safe in this use.
    /// </summary>
    public class TotpService : ITotpService
    {
        private const string Issuer = "Voyra";
        private const int SecretLength = 20;
        private const int StepSeconds = 30;
        private const int CodeLength = 6;

        // One step in each direction, for clocks that differ and codes that change while the user is typing.
        private static readonly VerificationWindow Window = new(previous: 1, future: 1);

        public byte[] GenerateSecret() => KeyGeneration.GenerateRandomKey(SecretLength);

        public long? FindStep(byte[] secret, string code) =>
            code.Length == CodeLength
            && new Totp(secret, StepSeconds, OtpHashMode.Sha1, CodeLength).VerifyTotp(code, out var step, Window)
                ? step
                : null;

        public string GetManualKey(byte[] secret) => Base32Encoding.ToString(secret).TrimEnd('=');

        public string GetUri(byte[] secret, string username) =>
            $"otpauth://totp/{Issuer}:{Uri.EscapeDataString(username)}?secret={GetManualKey(secret)}&issuer={Issuer}&algorithm=SHA1&digits={CodeLength}&period={StepSeconds}";
    }
}
