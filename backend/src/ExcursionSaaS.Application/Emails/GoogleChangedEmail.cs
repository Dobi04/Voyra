namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells the user that Google was connected or disconnected, in case someone else did it.</summary>
public static class GoogleChangedEmail
{
    public static string Subject(bool isConnected) =>
        isConnected ? "Google is connected to your account" : "Google is disconnected from your account";

    public static string BuildHtml(bool isConnected, string name)
    {
        var intro = isConnected
            ? "You can now sign in to your Voyra account with Google. Your other sessions have been signed out."
            : "Google can no longer be used to sign in to your Voyra account. Your other sessions have been signed out.";

        return EmailLayout.Build(
            Subject(isConnected),
            preview: intro,
            title: Subject(isConnected),
            name,
            intro,
            note: isConnected
                ? "You can disconnect Google on the My account page."
                : "Sign in with your username and password.",
            footer: "If this was not you, reset your Voyra password now and check the sign-in settings on the My account page.");
    }
}
