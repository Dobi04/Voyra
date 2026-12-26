using System.Security.Cryptography;
using System.Text;

namespace ExcursionSaaS.Application.Services;

/// <summary>
/// Recovery codes have 80 random bits, so a fast hash is enough: they cannot be guessed even from a stolen database.
/// The hash does not depend on the encryption key, so the codes still work if that key is lost.
/// </summary>
public static class RecoveryCodes
{
    public const int Count = 10;
    private const int Length = 16;
    private const int GroupLength = 4;

    public static List<string> Generate() =>
        Enumerable.Range(0, Count)
            .Select(_ => string.Join('-', RandomNumberGenerator.GetString(UserCodeService.CodeAlphabet, Length)
                .Chunk(GroupLength)
                .Select(group => new string(group))))
            .ToList();

    /// <summary>The user is part of the hash, so a copied row does not work for another account.</summary>
    public static string Hash(string code, int userId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"voyra-recovery:{userId}:{UserCodeService.Normalize(code)}")));
}
