namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells the user until when the deleted account can be restored.</summary>
public static class AccountDeletionScheduledEmail
{
    public const string Subject = "Your account will be deleted";

    public static string BuildHtml(string name, DateTime deletionDate, string? url)
    {
        var intro = $"Your Voyra account is no longer active. It will be deleted permanently on {EmailLayout.DateAndTime(deletionDate)}.";
        return EmailLayout.Build(
            Subject,
            preview: intro,
            title: Subject,
            name,
            intro,
            note: "Until then, you can restore it: log in as usual and confirm that you want it back. After that date, nobody can restore it.",
            footer: "If this was not you, reset your Voyra password now, then log in and restore the account.",
            button: new EmailButton(url, "Open Voyra"));
    }
}
