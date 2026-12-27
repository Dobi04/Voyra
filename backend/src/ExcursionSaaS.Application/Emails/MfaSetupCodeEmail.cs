namespace ExcursionSaaS.Application.Emails;

/// <summary>The code that confirms the start of the two-factor setup.</summary>
public static class MfaSetupCodeEmail
{
    public const string Subject = "Set up two-factor authentication";

    public static string BuildHtml(string name, string code, int validityMinutes) => EmailLayout.Build(
        Subject,
        preview: $"Your code is {code}. It is valid for {validityMinutes} minutes.",
        title: Subject,
        name,
        intro: "Enter this code in the app to start setting up two-factor authentication.",
        note: EmailLayout.CodeNote(validityMinutes),
        footer: "If you did not ask for this, someone is signed in to your account. Reset your Voyra password now.",
        code);
}
