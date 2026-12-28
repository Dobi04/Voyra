namespace ExcursionSaaS.Application.Emails;

/// <summary>Reminds a Manager whose role waits for two-factor authentication. One email, however many organisations there are.</summary>
public static class MfaReminderEmail
{
    public const string Subject = "Reminder: turn on two-factor authentication";
    public const string Page = "/account/mfa";

    public static string BuildHtml(string name, string? url)
    {
        const string intro = "You are a Manager in at least one organisation, but the rights of that role do not work yet.";
        return EmailLayout.Build(
            Subject,
            preview: intro,
            title: "Turn on two-factor authentication",
            name,
            intro,
            note: "The role needs two-factor authentication. Until you turn it on, you have the same rights as a participant. "
                + "You need an authenticator app on your phone, and you can set it up on the My account page.",
            footer: "We send this reminder once a week, until you turn it on or no longer have the role.",
            button: new EmailButton(url, "Set it up"));
    }
}
