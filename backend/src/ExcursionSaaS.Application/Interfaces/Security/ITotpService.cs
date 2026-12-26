namespace ExcursionSaaS.Application.Interfaces.Security;

/// <summary>Codes of an authenticator app (TOTP).</summary>
public interface ITotpService
{
    byte[] GenerateSecret();

    /// <summary>The time step the code belongs to, or null when it is wrong or no longer valid.</summary>
    long? FindStep(byte[] secret, string code);

    string GetManualKey(byte[] secret);

    /// <summary>The otpauth address for the QR code.</summary>
    string GetUri(byte[] secret, string username);
}
