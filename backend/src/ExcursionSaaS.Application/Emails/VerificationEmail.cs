namespace ExcursionSaaS.Application.Emails;

/// <summary>The code that confirms the email address of a new account.</summary>
public static class VerificationEmail
{
    public const string Subject = "Your Voyra verification code";

    public static string BuildHtml(string name, string code, int validityMinutes, bool isResend = false)
    {
        var title = isResend ? "Here is your new code" : "Confirm your email address";
        var intro = isResend
            ? "You asked for a new verification code. The previous one no longer works."
            : "Welcome to Voyra! Enter this code in the app to finish creating your account.";

        return EmailLayout.Build(
            Subject,
            preview: $"Your code is {code}. It is valid for {validityMinutes} minutes.",
            title,
            name,
            intro,
            note: EmailLayout.CodeNote(validityMinutes),
            footer: "If you did not create a Voyra account, you can ignore this email.",
            code);
    }
}
