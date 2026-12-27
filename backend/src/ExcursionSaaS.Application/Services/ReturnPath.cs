namespace ExcursionSaaS.Application.Services;

/// <summary>Accepts only paths inside the application, so that a link cannot send the user to another site after signing in.</summary>
internal static class ReturnPath
{
    public const string Default = "/";
    // Opening it again after signing in would leave the user on a page that waits for a new return from Google.
    private const string GoogleReturnPage = "/auth/google";
    private const int MaxLength = 200;

    public static string Clean(string? path) => IsInternal(path) ? path! : Default;

    // Browsers read // and /\ as the start of another address, and skip some control characters.
    private static bool IsInternal(string? path) =>
        !string.IsNullOrEmpty(path)
        && path.Length <= MaxLength
        && path[0] == '/'
        && !path.StartsWith("//", StringComparison.Ordinal)
        && !path.Contains('\\')
        && !path.Any(char.IsControl)
        && !path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWith(GoogleReturnPage, StringComparison.OrdinalIgnoreCase);
}
