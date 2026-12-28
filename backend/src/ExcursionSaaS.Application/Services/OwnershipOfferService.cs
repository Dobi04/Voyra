using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Organisations;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;

namespace ExcursionSaaS.Application.Services;

public class OwnershipOfferService : IOwnershipOfferService
{
    #region Constants and Constructor
    public const string NotFoundMessage = "This offer does not exist.";
    public const string MfaRequiredMessage = "Owners need two-factor authentication. Turn it on, and then accept the offer.";
    public const string ClosedMessage = "This offer is no longer open.";

    private readonly IOwnershipRepository _repository;
    private readonly IOrganisationRepository _organisationRepository;
    private readonly IOwnershipTransferProcess _process;
    private readonly ICurrentUserService _currentUserService;
    private readonly IEmailQueue _emailQueue;
    private readonly TimeProvider _time;

    public OwnershipOfferService(
        IOwnershipRepository repository,
        IOrganisationRepository organisationRepository,
        IOwnershipTransferProcess process,
        ICurrentUserService currentUserService,
        IEmailQueue emailQueue,
        TimeProvider time)
    {
        _repository = repository;
        _organisationRepository = organisationRepository;
        _process = process;
        _currentUserService = currentUserService;
        _emailQueue = emailQueue;
        _time = time;
    }
    #endregion

    #region Public Methods
    public async Task<List<OwnershipOfferDTO>> GetMineAsync(int userId)
    {
        var now = _time.Now();
        return (await _repository.GetPendingOffersAsync(userId))
            .Where(offer => offer.ExpiresAt > now) // The job may not have closed it yet.
            .Select(offer => new OwnershipOfferDTO
            {
                Id = offer.Id,
                OrganisationId = offer.OrganisationId,
                OrganisationName = offer.Organisation.OrganisationName,
                OrganisationLogo = offer.Organisation.OrganisationLogo,
                Kind = offer.Kind.ToString(),
                ExpiresAt = offer.ExpiresAt.AsUtc()
            })
            .ToList();
    }

    public Task AcceptAsync(int offerId, int userId) => AnswerAsync(offerId, userId, async (offer, organisation, actor, emails) =>
    {
        if (!OwnershipTransferProcess.CanTakeOver(offer, organisation, offer.Candidate))
            throw new InvalidOperationException(ClosedMessage);
        if (!OrganisationRolePolicy.CanBecomeOwner(offer.Candidate))
            throw new InvalidOperationException(MfaRequiredMessage);
        await _process.AcceptAsync(offer, organisation, actor, emails);
    });

    public Task DeclineAsync(int offerId, int userId) => AnswerAsync(offerId, userId, (offer, organisation, actor, emails) =>
        _process.CloseAndContinueAsync(offer, organisation, OwnershipOfferStatus.Declined, actor, emails));

    public async Task WithdrawAsync(int offerId, int userId)
    {
        var organisationId = await FindOwnTransferAsync(offerId, userId);

        var emails = await _repository.ExecuteWithLocksAsync(
            () => Task.FromResult(new RowLocks([organisationId], [userId])),
            async () =>
            {
                List<QueuedEmail> collected = [];
                var offer = await _repository.FindOfferAsync(offerId);
                var organisation = await _organisationRepository.GetOrganisationByIdAsync(organisationId);
                // The owner is another person when the offer was accepted in the meantime.
                if (offer == null || organisation == null || !IsOpen(offer, organisation) || organisation.OwnerId != userId)
                    throw new InvalidOperationException(ClosedMessage);

                await _process.CloseAndContinueAsync(offer, organisation, OwnershipOfferStatus.Cancelled, AuditActor.From(organisation.Owner, _currentUserService), collected);
                return collected;
            });
        emails.ForEach(_emailQueue.Enqueue);
    }
    #endregion

    #region Helpers
    private async Task AnswerAsync(int offerId, int userId, Func<OwnershipOffer, Organisation, AuditActor, List<QueuedEmail>, Task> answer)
    {
        var found = await FindOwnAsync(offerId, userId);
        var organisationId = found.OrganisationId;

        var emails = await _repository.ExecuteWithLocksAsync(
            async () => new RowLocks([organisationId], [userId, .. await _repository.GetManagerIdsAsync([organisationId])]),
            async () =>
            {
                List<QueuedEmail> collected = [];
                var offer = await FindOwnAsync(offerId, userId);
                var organisation = await _organisationRepository.GetOrganisationByIdAsync(organisationId)
                    ?? throw new KeyNotFoundException(NotFoundMessage);

                if (!IsOpen(offer, organisation) || offer.Candidate.DeactivatedAt != null)
                    throw new InvalidOperationException(ClosedMessage);

                await answer(offer, organisation, AuditActor.From(offer.Candidate, _currentUserService), collected);
                return collected;
            });
        emails.ForEach(_emailQueue.Enqueue);
    }

    /// <summary>
    /// The job closes offers a little later, so the time decides, not only the status. An offer also ends when the owner
    /// comes back, and a manual transfer when the owner leaves.
    /// </summary>
    private bool IsOpen(OwnershipOffer offer, Organisation organisation) =>
        offer.Status == OwnershipOfferStatus.Pending && offer.ExpiresAt > _time.Now()
        && OrganisationSuspension.IsSuspended(organisation) == (offer.Kind == OwnershipOfferKind.OwnerLeft);

    /// <summary>Returns the ID of the organisation.</summary>
    private async Task<int> FindOwnTransferAsync(int offerId, int userId) =>
        await _repository.FindOfferAsync(offerId) is { Kind: OwnershipOfferKind.Transfer } offer && offer.Organisation.OwnerId == userId
            ? offer.OrganisationId
            : throw new KeyNotFoundException(NotFoundMessage);

    private async Task<OwnershipOffer> FindOwnAsync(int offerId, int userId) =>
        await _repository.FindOfferAsync(offerId) is { } offer && offer.CandidateId == userId
            ? offer
            : throw new KeyNotFoundException(NotFoundMessage);
    #endregion
}
