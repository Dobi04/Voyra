using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells the members of a suspended organisation that nobody is left to take it over.</summary>
public static class OrganisationWithoutCandidateEmail
{
    public const string Subject = "An organisation will be deleted";

    public static string BuildHtml(string name, string organisationName, DateTime deletionDate)
    {
        var intro = $"{WebUtility.HtmlEncode(organisationName)} has no new owner, and nobody is left who can take over. It will be deleted on {EmailLayout.Date(deletionDate)}.";
        return EmailLayout.Build(
            Subject,
            preview: intro,
            title: Subject,
            name,
            intro,
            note: "Until then, you can open the organisation and save what you need. If the owner comes back, it will not be deleted.",
            footer: "You get this email because you are a member.");
    }
}
