using ExcursionSaaS.Application.Interfaces.Security;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ExcursionSaaS.Application.Services;

/// <summary>A username made from the Google profile. The user can change it before the account is created.</summary>
internal static class UsernameSuggestion
{
    public const int MaxAttempts = 5;

    private const int MinLength = 3;
    private const int MaxLength = 30; // Leaves room for a number.
    private const int NumberLimit = 10_000;
    private const string Fallback = "traveller";

    public static string Create(GoogleIdentity identity)
    {
        var fromName = Simplify($"{identity.Name}.{identity.Surname}");
        if (fromName.Length >= MinLength)
            return fromName;

        var fromEmail = Simplify(identity.Email.Split('@')[0]);
        return fromEmail.Length >= MinLength ? fromEmail : Fallback;
    }

    public static string CreateWithNumber(GoogleIdentity identity) => $"{Create(identity)}{RandomNumberGenerator.GetInt32(1, NumberLimit)}";

    /// <summary>Lower-case letters without accents, digits and dots.</summary>
    private static string Simplify(string text)
    {
        var result = new StringBuilder();
        // The accent of đ is a part of the letter, so normalization does not remove it.
        foreach (var character in text.ToLowerInvariant().Replace("đ", "dj").Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(character) || character == '.')
                result.Append(character);
            else if (char.GetUnicodeCategory(character) == UnicodeCategory.SpaceSeparator)
                result.Append('.');
        }

        var simplified = string.Join('.', result.ToString().Split('.', StringSplitOptions.RemoveEmptyEntries));
        return simplified.Length > MaxLength ? simplified[..MaxLength].TrimEnd('.') : simplified;
    }
}
