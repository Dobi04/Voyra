namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells the user that the password was changed, in case someone else did it.</summary>
public static class PasswordChangedEmail
{
    public const string Subject = "Your Voyra password was changed";

    public static string BuildHtml(string name) => EmailLayout.Build(
        Subject,
        preview: "You have been signed out on all devices.",
        title: "Your password was changed",
        name,
        intro: "The password of your Voyra account was just changed, and you have been signed out on all devices.",
        note: "If this was you, log in with the new password.",
        footer: "If this was not you, someone may have access to your email. Secure your email account first, then reset your Voyra password.");
}
