namespace ExcursionSaaS.Application.Emails;

/// <summary>The code that lets a user choose a new password.</summary>
public static class PasswordResetEmail
{
    public const string Subject = "Reset your Voyra password";

    public static string BuildHtml(string name, string code, int validityMinutes) => EmailLayout.Build(
        Subject,
        preview: $"Your code is {code}. It is valid for {validityMinutes} minutes.",
        title: "Reset your password",
        name,
        intro: "Enter this code in the app to choose a new password.",
        note: EmailLayout.CodeNote(validityMinutes),
        footer: "If you did not ask for this, you can ignore this email. Your password stays the same.",
        code);
}
