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

    /// <summary>The first email about an offer, and the reminder.</summary>
    public static QueuedEmail BuildOfferEmail(OwnershipOffer offer, string organisationName, User candidate, bool isReminder, IAppLinks links)
    {
        var (needsMfa, url) = (!OrganisationRolePolicy.CanBecomeOwner(candidate), links.To(OwnershipOfferEmail.Page));
        return offer.Kind == OwnershipOfferKind.Transfer
            ? new QueuedEmail(candidate.Email, OwnershipTransferOfferEmail.Subject(isReminder),
                OwnershipTransferOfferEmail.BuildHtml(isReminder, candidate.Name, organisationName, offer.ExpiresAt, needsMfa, url))
            : new QueuedEmail(candidate.Email, OwnershipOfferEmail.Subject(isReminder),
                OwnershipOfferEmail.BuildHtml(isReminder, candidate.Name, organisationName, offer.ExpiresAt, needsMfa, url));
    }

    public static QueuedEmail BuildCandidateResultEmail(User candidate, Organisation organisation, OwnershipOfferStatus status) => new(
        candidate.Email, OwnershipTransferResultEmail.Subject(status), OwnershipTransferResultEmail.BuildForCandidate(status, candidate.Name, organisation.OrganisationName));

    #region Steps
    public async Task OfferTransferAsync(Organisation organisation, User candidate, AuditActor actor, List<QueuedEmail> emails)
    {
        var now = _time.Now();
        if (await _repository.FindPendingOfferAsync(organisation.Id) is { } open)
        {
            if (open.ExpiresAt > now)
                throw new InvalidOperationException("The organisation is already offered to someone. Withdraw that offer first.");
            await CloseAndContinueAsync(open, organisation, OwnershipOfferStatus.Expired, AuditActor.System, emails); // The job has not done it yet.
        }
        if (await _repository.CountTransferOffersAsync(organisation.Id, since: now - OwnershipTransferPolicy.MaxOffersWindow) >= OwnershipTransferPolicy.MaxOffers)
            throw new InvalidOperationException(
                $"An organisation can be offered up to {OwnershipTransferPolicy.MaxOffers} times in {OwnershipTransferPolicy.MaxOffersWindow.TotalHours:0} hours. Try again later.");

        await AddOfferAsync(new OwnershipOffer
        {
            Kind = OwnershipOfferKind.Transfer,
            OrganisationId = organisation.Id,
            CandidateId = candidate.Id,
            IsChosenByOwner = true,
            CreatedAt = now,
            ExpiresAt = now + OwnershipTransferPolicy.OfferPeriod
        }, organisation, candidate, actor, emails);
    }

    public async Task StartAsync(Organisation organisation, int? successorId, AuditActor actor, List<QueuedEmail> emails)
    {
        await WriteAuditAsync(organisation, AuditAction.OrganisationSuspended, actor, new { Until = organisation.Owner.DeletionDueAt });

        // An open manual transfer ends here. Its candidate can get a new offer like everyone else.
        var transfer = await _repository.FindPendingOfferAsync(organisation.Id);
        if (transfer != null)
            await CloseAsync(transfer, OwnershipOfferStatus.Cancelled, actor);

        var hasCandidate = await TryOfferNextAsync(organisation, emails, successorId);
        if (transfer != null && (await _repository.FindPendingOfferAsync(organisation.Id))?.CandidateId != transfer.CandidateId)
            TellCandidate(transfer, organisation, emails);
        await NotifyMembersAsync(organisation, emails, member => new QueuedEmail(member.Email, OrganisationSuspendedEmail.Subject,
            OrganisationSuspendedEmail.BuildHtml(member.Name, organisation.OrganisationName, organisation.Owner.DeletionDueAt!.Value, hasCandidate,
                _links.To($"/organisations/{organisation.Id}"))));
    }

    public async Task CloseAndContinueAsync(OwnershipOffer offer, Organisation organisation, OwnershipOfferStatus status, AuditActor actor, List<QueuedEmail> emails)
    {
        await CloseAsync(offer, status, actor);
        if (offer.Kind == OwnershipOfferKind.Transfer)
        {
            TellOwner(offer, organisation, organisation.Owner, emails);
            TellCandidate(offer, organisation, emails);
            return;
        }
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

        // Voyra makes the offer, also when it is the consequence of what a person did.
        await AddOfferAsync(new OwnershipOffer
        {
            Kind = OwnershipOfferKind.OwnerLeft,
            OrganisationId = organisation.Id,
            CandidateId = candidate.Id,
            IsChosenByOwner = successorId != null,
            CreatedAt = now,
            ExpiresAt = now + AccountDeletionPolicy.OfferPeriod < dueAt ? now + AccountDeletionPolicy.OfferPeriod : dueAt
        }, organisation, candidate, AuditActor.System, emails);
        return true;
    }

    public async Task AcceptAsync(OwnershipOffer offer, Organisation organisation, AuditActor actor, List<QueuedEmail> emails)
    {
        var previousOwner = organisation.Owner;
        await CloseAsync(offer, OwnershipOfferStatus.Accepted, actor);
        ChangeOwner(organisation, offer.CandidateId);
        await WriteAuditAsync(organisation, AuditAction.OwnershipTransferred, actor, new { PreviousOwnerId = previousOwner.Id, NewOwnerId = offer.CandidateId });
        if (offer.Kind == OwnershipOfferKind.OwnerLeft)
            await WriteAuditAsync(organisation, AuditAction.OrganisationReactivated, actor);
        await _repository.SaveChangesAsync();

        var candidate = offer.Candidate;
        emails.Add(new QueuedEmail(candidate.Email, OwnershipReceivedEmail.Subject, OwnershipReceivedEmail.BuildHtml(
            candidate.Name, organisation.OrganisationName, _links.To($"/organisations/{organisation.Id}"))));
        if (offer.Kind == OwnershipOfferKind.OwnerLeft)
            await NotifyAvailableAsync(organisation, emails, exceptUserId: candidate.Id);
        else
            TellOwner(offer, organisation, previousOwner, emails);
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
    private async Task AddOfferAsync(OwnershipOffer offer, Organisation organisation, User candidate, AuditActor actor, List<QueuedEmail> emails)
    {
        _repository.Add(offer);
        await _auditLogRepository.AddAsync(actor.Entry(nameof(Organisation), organisation.Id, AuditAction.OwnershipOffered, offer.CreatedAt,
            new { offer.CandidateId, offer.IsChosenByOwner, offer.ExpiresAt, Kind = offer.Kind.ToString() }));
        await _repository.SaveChangesAsync();
        emails.Add(BuildOfferEmail(offer, organisation.OrganisationName, candidate, isReminder: false, _links));
    }

    private void TellOwner(OwnershipOffer offer, Organisation organisation, User owner, List<QueuedEmail> emails) =>
        emails.Add(new QueuedEmail(owner.Email, OwnershipTransferResultEmail.Subject(offer.Status), OwnershipTransferResultEmail.BuildForOwner(
            offer.Status, owner.Name, organisation.OrganisationName, offer.Candidate.Username, _links.To($"/organisations/{organisation.Id}"))));

    private static void TellCandidate(OwnershipOffer offer, Organisation organisation, List<QueuedEmail> emails)
    {
        if (offer.Candidate.DeactivatedAt == null)
            emails.Add(BuildCandidateResultEmail(offer.Candidate, organisation, offer.Status));
    }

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
