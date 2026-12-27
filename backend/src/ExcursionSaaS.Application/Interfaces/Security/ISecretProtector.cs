namespace ExcursionSaaS.Application.Interfaces.Security;

/// <summary>Encrypts a user's secret for the database, with a key that is not stored there.</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] secret, int userId);

    /// <summary>Returns null when the data was changed, belongs to another user or was encrypted with another key.</summary>
    byte[]? Unprotect(byte[] data, int userId);
}
