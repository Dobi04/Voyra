using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Organisations;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Organisations;

namespace ExcursionSaaS.Application.Services;

public class OwnershipTransferProcess : IOwnershipTransferProcess
{
    #region Constructor
    private readonly IOwnershipRepository _repository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IAppLinks _links;
    private readonly TimeProvider _time;

    public OwnershipTransferProcess(IOwnershipRepository repository, IAuditLogRepository auditLogRepository, IAppLinks links, TimeProvider time)
    {
        _repository = repository;
        _auditLogRepository = auditLogRepository;
        _links = links;
        _time = time;
    }
    #endregion

    #region Rules
    /// <summary>Whether the candidate of an open offer can still take over.</summary>
    public static bool CanTakeOver(OwnershipOffer offer, Organisation organisation, User? candidate)
    {
        var membership = organisation.Members.FirstOrDefault(m => m.MemberId == offer.CandidateId);
        return candidate is { DeactivatedAt: null }
            && membership != null
            && (offer.IsChosenByOwner || OrganisationRolePolicy.SuccessorRoles.Contains(membership.Role));
    }

    /// <summary>The same change for a manual transfer and an accepted offer. The new owner must be a member.</summary>
    public static void ChangeOwner(Organisation organisation, int newOwnerId)
    {
        if (organisation.Members.FirstOrDefault(m => m.MemberId == organisation.OwnerId) is { } previousOwner)
            previousOwner.Role = OrganisationMemberRole.Participant;

        organisation.OwnerId = newOwnerId;
        organisation.Members.First(m => m.MemberId == newOwnerId).Role = OrganisationMemberRole.Owner;
    }
    #endregion

    #region Steps
    public async Task StartAsync(Organisation organisation, int? successorId, AuditActor actor, List<QueuedEmail> emails)
    {
        await WriteAuditAsync(organisation, AuditAction.OrganisationSuspended, actor, new { Until = organisation.Owner.DeletionDueAt });

        var hasCandidate = await TryOfferNextAsync(organisation, emails, successorId);
        await NotifyMembersAsync(organisation, emails, member => new QueuedEmail(member.Email, OrganisationSuspendedEmail.Subject,
            OrganisationSuspendedEmail.BuildHtml(member.Name, organisation.OrganisationName, organisation.Owner.DeletionDueAt!.Value, hasCandidate,
                _links.To($"/organisations/{organisation.Id}"))));
    }

    public async Task CloseAndContinueAsync(OwnershipOffer offer, Organisation organisation, OwnershipOfferStatus status, AuditActor actor, List<QueuedEmail> emails)
    {
        await CloseAsync(offer, status, actor);
        if (await TryOfferNextAsync(organisation, emails))
            return;

        await NotifyMembersAsync(organisation, emails, member => new QueuedEmail(member.Email, OrganisationWithoutCandidateEmail.Subject,
            OrganisationWithoutCandidateEmail.BuildHtml(member.Name, organisation.OrganisationName, organisation.Owner.DeletionDueAt!.Value)));
    }

    public async Task<bool> TryOfferNextAsync(Organisation organisation, List<QueuedEmail> emails, int? successorId = null)
    {
        var now = _time.Now();
        if (organisation.Owner is not { DeactivatedAt: { } deactivatedAt, DeletionDueAt: { } dueAt } || dueAt - now < AccountDeletionPolicy.MinOfferPeriod)
            return false;

        var candidate = successorId is { } id
            ? await _repository.FindActiveMemberAsync(organisation.Id, id)
            : await _repository.FindNextCandidateAsync(organisation.Id, OrganisationRolePolicy.SuccessorRoles, since: deactivatedAt);
        if (candidate == null)
            return false;

        var offer = new OwnershipOffer
        {
            OrganisationId = organisation.Id,
            CandidateId = candidate.Id,
            IsChosenByOwner = successorId != null,
            CreatedAt = now,
            ExpiresAt = now + AccountDeletionPolicy.OfferPeriod < dueAt ? now + AccountDeletionPolicy.OfferPeriod : dueAt
        };
        _repository.Add(offer);
        // Voyra makes the offer, also when it is the consequence of what a person did.
        await _auditLogRepository.AddAsync(AuditActor.System.Entry(nameof(Organisation), organisation.Id, AuditAction.OwnershipOffered, now,
            new { offer.CandidateId, offer.IsChosenByOwner, offer.ExpiresAt }));
        await _repository.SaveChangesAsync();

        emails.Add(new QueuedEmail(candidate.Email, OwnershipOfferEmail.Subject(isReminder: false), OwnershipOfferEmail.BuildHtml(
            isReminder: false, candidate.Name, organisation.OrganisationName, offer.ExpiresAt, !OrganisationRolePolicy.CanBecomeOwner(candidate), _links.To(OwnershipOfferEmail.Page))));
        return true;
    }

    public async Task AcceptAsync(OwnershipOffer offer, Organisation organisation, AuditActor actor, List<QueuedEmail> emails)
    {
        var previousOwnerId = organisation.OwnerId;
        await CloseAsync(offer, OwnershipOfferStatus.Accepted, actor);
        ChangeOwner(organisation, offer.CandidateId);
        await WriteAuditAsync(organisation, AuditAction.OwnershipTransferred, actor, new { PreviousOwnerId = previousOwnerId, NewOwnerId = offer.CandidateId });
        await WriteAuditAsync(organisation, AuditAction.OrganisationReactivated, actor);
        await _repository.SaveChangesAsync();

        var candidate = offer.Candidate;
        emails.Add(new QueuedEmail(candidate.Email, OwnershipReceivedEmail.Subject, OwnershipReceivedEmail.BuildHtml(
            candidate.Name, organisation.OrganisationName, _links.To($"/organisations/{organisation.Id}"))));
        await NotifyAvailableAsync(organisation, emails, exceptUserId: candidate.Id);
    }

    public async Task CancelAsync(Organisation organisation, AuditActor actor, List<QueuedEmail> emails)
    {
        if (await _repository.FindPendingOfferAsync(organisation.Id) is { } offer)
            await CloseAsync(offer, OwnershipOfferStatus.Cancelled, actor);
        await WriteAuditAsync(organisation, AuditAction.OrganisationReactivated, actor);
        await _repository.SaveChangesAsync();
        await NotifyAvailableAsync(organisation, emails, exceptUserId: organisation.OwnerId);
    }
    #endregion

    #region Helpers
    private async Task CloseAsync(OwnershipOffer offer, OwnershipOfferStatus status, AuditActor actor)
    {
        offer.Status = status;
        offer.ClosedAt = _time.Now();
        var action = status switch
        {
            OwnershipOfferStatus.Accepted => AuditAction.OwnershipOfferAccepted,
            OwnershipOfferStatus.Declined => AuditAction.OwnershipOfferDeclined,
            OwnershipOfferStatus.Expired => AuditAction.OwnershipOfferExpired,
            OwnershipOfferStatus.Cancelled => AuditAction.OwnershipOfferCancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };
        await _auditLogRepository.AddAsync(actor.Entry(nameof(Organisation), offer.OrganisationId, action, _time.Now(), new { OfferId = offer.Id, offer.CandidateId }));
        await _repository.SaveChangesAsync();
    }

    private Task WriteAuditAsync(Organisation organisation, AuditAction action, AuditActor actor, object? details = null) =>
        _auditLogRepository.AddAsync(actor.Entry(nameof(Organisation), organisation.Id, action, _time.Now(), details));

    private Task NotifyAvailableAsync(Organisation organisation, List<QueuedEmail> emails, int exceptUserId) =>
        NotifyMembersAsync(organisation, emails, member => new QueuedEmail(member.Email, OrganisationAvailableEmail.Subject,
            OrganisationAvailableEmail.BuildHtml(member.Name, organisation.OrganisationName, _links.To($"/organisations/{organisation.Id}"))), exceptUserId);

    private async Task NotifyMembersAsync(Organisation organisation, List<QueuedEmail> emails, Func<MemberContact, QueuedEmail> create, int? exceptUserId = null) =>
        emails.AddRange((await _repository.GetActiveMembersAsync(organisation.Id)).Where(m => m.UserId != exceptUserId).Select(create));
    #endregion
}
