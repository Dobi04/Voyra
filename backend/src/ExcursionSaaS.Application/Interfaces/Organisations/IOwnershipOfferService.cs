using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Application.Interfaces.Communication;

namespace ExcursionSaaS.Application.Interfaces.Organisations;

/// <summary>Answers to offers. An offer of somebody else gets the same answer as one that does not exist.</summary>
public interface IOwnershipOfferService
{
    Task<List<OwnershipOfferDTO>> GetMineAsync(int userId);
    Task AcceptAsync(int offerId, int userId);
    Task DeclineAsync(int offerId, int userId);
    /// <summary>For the owner who made the offer of a manual transfer.</summary>
    Task WithdrawAsync(int offerId, int userId);
}

/// <summary>
/// The steps of giving an organisation to someone else, by its owner or after the owner deleted the account. Every method must run while the organisation and its
/// possible candidates are locked. Emails are only collected, because the transaction can still fail or start again.
/// </summary>
public interface IOwnershipTransferProcess
{
    /// <summary>Suspends the organisation and sends the first offer. The owner must already be saved as deactivated.</summary>
    Task StartAsync(Organisation organisation, int? successorId, AuditActor actor, List<QueuedEmail> emails);

    /// <summary>
    /// Offers the organisation to an active member. Until they accept, it stays with its owner and works as before.
    /// Throws when there is already an open offer, or there have been too many.
    /// </summary>
    Task OfferTransferAsync(Organisation organisation, User candidate, AuditActor actor, List<QueuedEmail> emails);

    /// <summary>
    /// Closes an offer without a new owner. If the previous owner has left, makes the next one. After a manual transfer
    /// the organisation stays with its owner, and both people are told.
    /// </summary>
    Task CloseAndContinueAsync(OwnershipOffer offer, Organisation organisation, OwnershipOfferStatus status, AuditActor actor, List<QueuedEmail> emails);

    /// <summary>Makes the next offer, if there is a candidate and enough time.</summary>
    Task<bool> TryOfferNextAsync(Organisation organisation, List<QueuedEmail> emails, int? successorId = null);

    /// <summary>Accepts an offer that has already been checked.</summary>
    Task AcceptAsync(OwnershipOffer offer, Organisation organisation, AuditActor actor, List<QueuedEmail> emails);

    /// <summary>The owner came back: closes the open offer and tells the members that the organisation works again.</summary>
    Task CancelAsync(Organisation organisation, AuditActor actor, List<QueuedEmail> emails);
}
