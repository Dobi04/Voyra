using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Application.Interfaces.Communication;

namespace ExcursionSaaS.Application.Interfaces.Organisations;

/// <summary>The offers of the signed-in user. An offer of somebody else gets the same answer as one that does not exist.</summary>
public interface IOwnershipOfferService
{
    Task<List<OwnershipOfferDTO>> GetMineAsync(int userId);
    Task AcceptAsync(int offerId, int userId);
    Task DeclineAsync(int offerId, int userId);
}

/// <summary>
/// The steps of a transfer after the owner deleted the account. Every method must run while the organisation and its
/// possible candidates are locked. Emails are only collected, because the transaction can still fail or start again.
/// </summary>
public interface IOwnershipTransferProcess
{
    /// <summary>Suspends the organisation and sends the first offer. The owner must already be saved as deactivated.</summary>
    Task StartAsync(Organisation organisation, int? successorId, AuditActor actor, List<QueuedEmail> emails);

    /// <summary>Closes an offer without a new owner, and makes the next one.</summary>
    Task CloseAndContinueAsync(OwnershipOffer offer, Organisation organisation, OwnershipOfferStatus status, AuditActor actor, List<QueuedEmail> emails);

    /// <summary>Makes the next offer, if there is a candidate and enough time.</summary>
    Task<bool> TryOfferNextAsync(Organisation organisation, List<QueuedEmail> emails, int? successorId = null);

    /// <summary>Accepts an offer that has already been checked.</summary>
    Task AcceptAsync(OwnershipOffer offer, Organisation organisation, AuditActor actor, List<QueuedEmail> emails);

    /// <summary>The owner came back: closes the open offer and tells the members that the organisation works again.</summary>
    Task CancelAsync(Organisation organisation, AuditActor actor, List<QueuedEmail> emails);
}
