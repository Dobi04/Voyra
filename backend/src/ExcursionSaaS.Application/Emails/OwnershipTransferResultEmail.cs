using ExcursionSaaS.Domain.Enums.Organisations;
using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>Tells the owner and the candidate how the offer of a manual transfer ended.</summary>
public static class OwnershipTransferResultEmail
{
    public static string Subject(OwnershipOfferStatus status) => status switch
    {
        OwnershipOfferStatus.Accepted => "Your organisation has a new owner",
        OwnershipOfferStatus.Declined => "An offer of an organisation was declined",
        OwnershipOfferStatus.Expired => "An offer of an organisation has expired",
        OwnershipOfferStatus.Cancelled => "An offer of an organisation is no longer open",
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };

    /// <param name="candidateUsername">Never the name, which other members do not see.</param>
    public static string BuildForOwner(OwnershipOfferStatus status, string name, string organisationName, string candidateUsername, string? url)
    {
        var (organisation, candidate) = (WebUtility.HtmlEncode(organisationName), WebUtility.HtmlEncode(candidateUsername));
        var isAccepted = status == OwnershipOfferStatus.Accepted;
        return Build(status, name, url,
            intro: status switch
            {
                OwnershipOfferStatus.Accepted => $"{candidate} accepted your offer and is now the owner of {organisation}.",
                OwnershipOfferStatus.Declined => $"{candidate} declined to become the owner of {organisation}.",
                OwnershipOfferStatus.Expired => $"{candidate} did not answer in time, so the offer to become the owner of {organisation} has expired.",
                _ => $"The offer to {candidate} to become the owner of {organisation} is no longer open. It was withdrawn, or this person is no longer a member."
            },
            note: isAccepted
                ? "You are now a participant, and the new owner manages the organisation."
                : "You are still the owner, and nothing has changed. You can offer the organisation to someone else on its page.");
    }

    /// <summary>Not for an accepted offer: the new owner gets OwnershipReceivedEmail.</summary>
    public static string BuildForCandidate(OwnershipOfferStatus status, string name, string organisationName)
    {
        var organisation = WebUtility.HtmlEncode(organisationName);
        return Build(status, name, url: null,
            intro: status switch
            {
                OwnershipOfferStatus.Declined => $"You declined to become the owner of {organisation}.",
                OwnershipOfferStatus.Expired => $"The time to answer the offer to become the owner of {organisation} has passed.",
                _ => $"The offer to become the owner of {organisation} is no longer open."
            },
            // An offer is also cancelled when the member was removed or the organisation deleted, so this must not say that nothing changed.
            note: status == OwnershipOfferStatus.Cancelled
                ? "You can no longer accept it, and you do not have to do anything."
                : "The organisation stays with its owner, and nothing changes for you.");
    }

    private static string Build(OwnershipOfferStatus status, string name, string? url, string intro, string note) => EmailLayout.Build(
        Subject(status),
        preview: intro,
        title: Subject(status),
        name,
        intro,
        note,
        footer: "You get this email because the offer was yours or was made to you.",
        button: new EmailButton(url, "Open the organisation"));
}
