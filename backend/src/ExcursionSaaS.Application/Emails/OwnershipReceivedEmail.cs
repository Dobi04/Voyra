using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells a member that they are the new owner, after a manual transfer or an accepted offer.</summary>
public static class OwnershipReceivedEmail
{
    public const string Subject = "You are now the owner of an organisation";

    public static string BuildHtml(string name, string organisationName, bool hasMfa, string? url)
    {
        var intro = $"You are now the owner of {WebUtility.HtmlEncode(organisationName)}.";
        return EmailLayout.Build(
            Subject,
            preview: intro,
            title: Subject,
            name,
            intro,
            note: "You can edit the organisation, manage its members and their roles, and transfer or delete it."
                + (hasMfa ? string.Empty : "<br><br>Owners should protect their accounts with two-factor authentication. You can turn it on on the My account page."),
            footer: "If you did not expect this, you can transfer the ownership to another member.",
            button: new EmailButton(url, "Open the organisation"));
    }
}
