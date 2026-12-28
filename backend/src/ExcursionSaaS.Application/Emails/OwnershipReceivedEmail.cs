using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells a member that they are the new owner, after they accepted an offer.</summary>
public static class OwnershipReceivedEmail
{
    public const string Subject = "You are now the owner of an organisation";

    public static string BuildHtml(string name, string organisationName, string? url)
    {
        var intro = $"You are now the owner of {WebUtility.HtmlEncode(organisationName)}.";
        return EmailLayout.Build(
            Subject,
            preview: intro,
            title: Subject,
            name,
            intro,
            note: "You can edit the organisation, manage its members and their roles, and delete it. You can also offer it to another member, who must accept it.",
            footer: "You get this email because you accepted the offer.",
            button: new EmailButton(url, "Open the organisation"));
    }
}
