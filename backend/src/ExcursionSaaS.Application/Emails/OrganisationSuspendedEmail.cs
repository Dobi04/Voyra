using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells the members that the organisation cannot be used until it gets a new owner.</summary>
public static class OrganisationSuspendedEmail
{
    public const string Subject = "An organisation is suspended";

    public static string BuildHtml(string name, string organisationName, DateTime until, bool hasCandidate, string? url)
    {
        var intro = $"{WebUtility.HtmlEncode(organisationName)} is suspended, because its owner has left Voyra.";
        var next = hasCandidate
            ? $"We have asked another member to take over. If nobody does by {EmailLayout.Date(until)}, the organisation will be deleted."
            : $"There is nobody who can take over. The organisation will be deleted on {EmailLayout.Date(until)}, unless the owner comes back.";
        return EmailLayout.Build(
            Subject,
            preview: intro,
            title: Subject,
            name,
            intro,
            note: $"You can still open the organisation, but nothing in it can be changed. {next}",
            footer: "You get this email because you are a member. We will write to you when the organisation works again.",
            button: new EmailButton(url, "Open the organisation"));
    }
}
