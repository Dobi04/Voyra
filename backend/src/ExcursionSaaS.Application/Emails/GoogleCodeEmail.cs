namespace ExcursionSaaS.Application.Emails;

/// <summary>The code that confirms connecting or disconnecting Google when MFA is off.</summary>
public static class GoogleCodeEmail
{
    public static string Subject(bool isConnecting) => isConnecting ? "Connect Google to your account" : "Disconnect Google from your account";

    public static string BuildHtml(bool isConnecting, string name, string code, int validityMinutes) => EmailLayout.Build(
        Subject(isConnecting),
        preview: $"Your code is {code}. It is valid for {validityMinutes} minutes.",
        title: Subject(isConnecting),
        name,
        intro: isConnecting
            ? "Enter this code in the app to connect your Google account."
            : "Enter this code in the app to disconnect your Google account.",
        note: EmailLayout.CodeNote(validityMinutes),
        footer: "If you did not ask for this, someone is signed in to your account. Reset your Voyra password now.",
        code);
}
