namespace ExcursionSaaS.Application.Emails;

/// <summary>The code that confirms deleting the account when MFA is off.</summary>
public static class AccountDeletionCodeEmail
{
    public const string Subject = "Delete your Voyra account";

    public static string BuildHtml(string name, string code, int validityMinutes) => EmailLayout.Build(
        Subject,
        preview: $"Your code is {code}. It is valid for {validityMinutes} minutes.",
        title: Subject,
        name,
        intro: "Enter this code in the app to delete your account.",
        note: EmailLayout.CodeNote(validityMinutes),
        footer: "If you did not ask for this, someone is signed in to your account. Reset your Voyra password now.",
        code);
}
