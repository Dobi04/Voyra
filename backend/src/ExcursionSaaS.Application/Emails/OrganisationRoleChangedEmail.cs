using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells a member that the owner gave them another role in the organisation.</summary>
public static class OrganisationRoleChangedEmail
{
    // Without the name of the organisation, because the owner chooses it.
    public const string Subject = "Your role in an organisation has changed";

    public static string BuildHtml(string name, string organisationName, string role, string description, bool isWaitingForMfa)
    {
        var intro = $"Your role in the organisation {WebUtility.HtmlEncode(organisationName)} is now {role}.";
        var mfa = isWaitingForMfa
            ? "<br><br>This role needs two-factor authentication. Until you turn it on, you have the same rights as a participant. "
                + "You can set it up on the My account page."
            : string.Empty;

        return EmailLayout.Build(
            Subject,
            preview: intro,
            title: Subject,
            name,
            intro,
            note: $"About this role: {description}{mfa}",
            footer: "The owner of the organisation assigns the roles. Contact them if you did not expect this change.");
    }
}
