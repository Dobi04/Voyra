using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells the members that a suspended organisation works again.</summary>
public static class OrganisationAvailableEmail
{
    public const string Subject = "An organisation works again";

    public static string BuildHtml(string name, string organisationName, string? url)
    {
        var intro = $"{WebUtility.HtmlEncode(organisationName)} has an owner again and works as before.";
        return EmailLayout.Build(
            Subject,
            preview: intro,
            title: Subject,
            name,
            intro,
            note: "Your membership and your role have not changed. Offers to take over the organisation are no longer open.",
            footer: "You get this email because you are a member.",
            button: new EmailButton(url, "Open the organisation"));
    }
}
