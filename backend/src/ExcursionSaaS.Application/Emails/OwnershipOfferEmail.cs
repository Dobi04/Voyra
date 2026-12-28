using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Asks a member to take over an organisation, and reminds them before the offer ends. The link accepts nothing.</summary>
public static class OwnershipOfferEmail
{
    /// <summary>The page with the buttons to accept and decline.</summary>
    public const string Page = "/my-organisations";

    // Without the name of the organisation, because its owner chooses it.
    public static string Subject(bool isReminder) =>
        isReminder ? "Reminder: an organisation needs a new owner" : "An organisation needs a new owner";

    public static string BuildHtml(bool isReminder, string name, string organisationName, DateTime expiresAt, bool needsMfa, string? url)
    {
        var intro = $"The owner of {WebUtility.HtmlEncode(organisationName)} has left Voyra, and you can take over the organisation.";
        return EmailLayout.Build(
            Subject(isReminder),
            preview: intro,
            title: Subject(isReminder),
            name,
            intro,
            note: $"Answer by <strong>{EmailLayout.DateAndTime(expiresAt)}</strong> on the page My Organisations. Until someone takes over, the organisation is suspended and can only be read. "
                + "If you decline or do not answer, the next Manager gets the offer, if there is one."
                + (needsMfa ? "<br><br>Owners need two-factor authentication, so turn it on before you accept. You can do it on the My account page." : string.Empty),
            footer: "Nothing changes until you accept the offer in the app.",
            button: new EmailButton(url, "See the offer"));
    }
}
