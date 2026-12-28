using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Asks a member to accept an organisation that its owner wants to transfer, and reminds them before the offer ends.</summary>
public static class OwnershipTransferOfferEmail
{
    // Without the name of the organisation, because its owner chooses it.
    public static string Subject(bool isReminder) =>
        isReminder ? "Reminder: an organisation is offered to you" : "An organisation is offered to you";

    public static string BuildHtml(bool isReminder, string name, string organisationName, DateTime expiresAt, bool needsMfa, string? url)
    {
        var intro = $"The owner of {WebUtility.HtmlEncode(organisationName)} wants you to become its new owner.";
        return EmailLayout.Build(
            Subject(isReminder),
            preview: intro,
            title: Subject(isReminder),
            name,
            intro,
            note: $"Accept or decline by <strong>{EmailLayout.DateAndTime(expiresAt)}</strong> on the page My Organisations. "
                + "The owner manages the organisation and its members, and is responsible for its costs, such as a subscription. "
                + "You can later offer it to another member, who must accept it too."
                + (needsMfa ? "<br><br>Owners need two-factor authentication, so turn it on before you accept. You can do it on the My account page. You can decline without it." : string.Empty),
            footer: "Nothing changes until you accept the offer in the app. If you do not answer, the organisation stays with its owner.",
            button: new EmailButton(url, "See the offer"));
    }
}
