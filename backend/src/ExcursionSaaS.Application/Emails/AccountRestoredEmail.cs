namespace ExcursionSaaS.Application.Emails;

/// <summary>Confirms that a deleted account is active again.</summary>
public static class AccountRestoredEmail
{
    public const string Subject = "Your account is restored";

    public static string BuildHtml(string name) => EmailLayout.Build(
        Subject,
        preview: "Your Voyra account is active again and will not be deleted.",
        title: Subject,
        name,
        intro: "Your Voyra account is active again and will not be deleted.",
        note: "You are a member of the same organisations as before, except those that were deleted or that you were removed from. "
            + "If somebody took over an organisation in the meantime, you are a participant in it.",
        footer: "If this was not you, reset your Voyra password now.");
}
