using ExcursionSaaS.Application.DTOs.OrganisationDTOs;
using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Application.DTOs.Common;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using System.Text.Json;

namespace ExcursionSaaS.Application.Services
{
    public class OrganisationService : IOrganisationService
    {
        #region Constants and Constructors
        private readonly IOrganisationRepository _organisationRepository;
        private readonly INotificationRepository _notificationRepository;
        private readonly IUserRepository _userRepository;
        private readonly IUserMfaRepository _mfaRepository;
        private readonly IAuditLogRepository _auditLogRepository;
        private readonly ICurrentUserService _currentUserService;
        private readonly IEmailQueue _emailQueue;
        private readonly IOwnershipRepository _ownershipRepository;
        private readonly IOwnershipTransferProcess _transferProcess;
        private readonly TimeProvider _time;

        /// <summary>How many organisations an account may own when it creates one. Admins have no limit.</summary>
        public const int MaxOwnedOrganisations = 2;

        private const string LogoUrlPrefix = "/api/uploads/logos/";

        public OrganisationService(
            IOrganisationRepository organisationRepository,
            INotificationRepository notificationRepository,
            IUserRepository userRepository,
            IUserMfaRepository mfaRepository,
            IAuditLogRepository auditLogRepository,
            ICurrentUserService currentUserService,
            IEmailQueue emailQueue,
            IOwnershipRepository ownershipRepository,
            IOwnershipTransferProcess transferProcess,
            TimeProvider time)
        {
            _organisationRepository = organisationRepository;
            _notificationRepository = notificationRepository;
            _userRepository = userRepository;
            _mfaRepository = mfaRepository;
            _auditLogRepository = auditLogRepository;
            _currentUserService = currentUserService;
            _emailQueue = emailQueue;
            _ownershipRepository = ownershipRepository;
            _transferProcess = transferProcess;
            _time = time;
        }
        #endregion

        #region Public Methods
        public async Task<List<JoinedOrganisationDTO>> GetJoinedOrganisationsAsync(int requesterId)
        {
            var memberships = await _organisationRepository.GetMembershipsByUserAsync(requesterId);
            var isWaitingForMfa = memberships.Any(m => OrganisationRolePolicy.For(m.Role).RequiresMfa) && !await HasMfaAsync(requesterId);
            var unreadNotificationsCount = await _notificationRepository.GetUnreadNotificationCountsForUserAsync(requesterId);

            return memberships.Select(m => new JoinedOrganisationDTO
            {
                OrganisationId = m.OrganisationId,
                OrganisationName = m.OrganisationName,
                OrganisationLogo = m.OrganisationLogo,
                OrganisationDescription = m.OrganisationDescription,
                Type = m.Type,
                Status = m.Status.ToString(),
                SubscriptionType = m.SubscriptionType.ToString(),
                PaymentStatus = m.PaymentStatus.ToString(),
                MyRole = m.Role.ToString(),
                IsWaitingForMfa = isWaitingForMfa && OrganisationRolePolicy.For(m.Role).RequiresMfa,
                JoinedAt = m.JoinedAt,
                SuspendedUntil = m.SuspendedUntil?.AsUtc(),
                MemberCount = m.MemberCount,
                UnreadNotificationsCount = unreadNotificationsCount.GetValueOrDefault(m.OrganisationId, 0)
            }).ToList();
        }

        public async Task<List<OrganisationSummaryDTO>> GetOwnedOrganisationsAsync(int requesterId)
        {
            var owned = await _organisationRepository.GetOwnedByUserAsync(requesterId);
            return owned.Select(ToSummaryDTO).ToList();
        }

        public async Task<List<OrganisationSummaryDTO>> GetTopOrganisationsAsync(double? latitude, double? longitude, int count, int requesterId)
        {
            if (latitude.HasValue && longitude.HasValue)
            {
                var topOrganisations = await _organisationRepository.GetPublicActiveByCordinatesAsync(latitude.Value, longitude.Value, count);
                return await ToMarkedSummariesAsync(topOrganisations, requesterId);
            }
            var top = await _organisationRepository.GetTopByPopularityAsync(count);
            return await ToMarkedSummariesAsync(top, requesterId);
        }

        public async Task<OrganisationDetailsDTO> GetOrganisationByIdAsync(int organisationId, int requesterId)
        {
            var organisation = await _organisationRepository.GetOrganisationByIdAsync(organisationId)
                ?? throw new KeyNotFoundException("Organisation not found");

            var myRole = GetRoleOf(organisation, requesterId);
            EnsureCanView(organisation.Visibility, organisation.Status, OrganisationSuspension.IsSuspended(organisation),
                isOwner: organisation.OwnerId == requesterId, isMember: myRole != null);

            var isWaitingForMfa = myRole is { } role && OrganisationRolePolicy.For(role).RequiresMfa && !await HasMfaAsync(requesterId);
            var details = ToDetailsDTO(organisation, myRole, isWaitingForMfa, await _organisationRepository.CountActiveMembersAsync(organisationId));
            if (organisation.OwnerId == requesterId && await _ownershipRepository.FindPendingOfferAsync(organisationId) is { } offer && offer.ExpiresAt > _time.Now())
                details.PendingTransfer = new PendingTransferDTO
                {
                    OfferId = offer.Id,
                    CandidateUsername = offer.Candidate.Username,
                    ExpiresAt = offer.ExpiresAt.AsUtc()
                };
            return details;
        }

        public async Task<PagedResponseDTO<OrganisationMemberDTO>> GetMembersAsync(int organisationId, int requesterId, int page, int pageSize)
        {
            var access = await _organisationRepository.GetAccessAsync(organisationId, requesterId)
                ?? throw new KeyNotFoundException("Organisation not found");

            var isOwner = access.OwnerId == requesterId;
            var isMember = isOwner || access.HasMembership;
            EnsureCanView(access.Visibility, access.Status, access.IsSuspended, isOwner, isMember);
            // Administrators have no exception: they do not see who belongs to other people's organisations.
            if (!isMember)
                throw new UnauthorizedAccessException("Only members can see the members of this organisation.");

            page = Math.Clamp(page, 1, PaginationConstants.MaxPage);
            pageSize = pageSize <= 0 ? PaginationConstants.DefaultPageSize : Math.Min(pageSize, PaginationConstants.MaxPageSize);

            var (items, totalCount) = await _organisationRepository.GetMembersAsync(organisationId, page, pageSize);
            foreach (var member in items)
                member.JoinedAt = member.JoinedAt.AsUtc();
            await MarkWaitingForMfaAsync(items, requesterId, isOwner);

            return new PagedResponseDTO<OrganisationMemberDTO>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
                TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
            };
        }

        // Locked, so that nobody joins an organisation at the moment when it is suspended, or with an account that is being deleted.
        public Task JoinOrganisationAsync(int organisationId, int requesterId) => ChangeAsync(organisationId, lockedUserId: requesterId, change: async organisation =>
        {
            await EnsureActiveAccountAsync(requesterId);
            if (OrganisationSuspension.IsSuspended(organisation))
            {
                if (GetRoleOf(organisation, requesterId) == null)
                    throw new KeyNotFoundException("Organisation not found");
                throw new InvalidOperationException(OrganisationSuspension.Message);
            }

            if(organisation.Visibility == OrganisationVisibility.Private)   //will need a check for invitation in the future
                throw new UnauthorizedAccessException("You cannot join a private organisation without an invitation.");
            if(organisation.Status != OrganisationStatus.Active)
                throw new InvalidOperationException("You cannot join an organisation that is not active.");

            var alreadyMember = organisation.OwnerId == requesterId || organisation.Members.Any(m => m.MemberId == requesterId);
            if (alreadyMember)
                throw new InvalidOperationException("You are already a member of this organisation.");

            var paymentStatus = organisation.SubscriptionType == OrganisationSubscriptionType.Free
                ? MemberSubscriptionStatus.Free
                : MemberSubscriptionStatus.PendingPayment;

            await _organisationRepository.AddMemberAsync(new OrganisationMember
            {
                OrganisationId = organisationId,
                MemberId = requesterId,
                Role = OrganisationMemberRole.Participant,
                PaymentStatus = paymentStatus,
                JoinedAt = DateTime.UtcNow
            });
        });

        public async Task LeaveOrganisationAsync(int organisationId, int requesterId)
        {
            // The managers are locked too: when a candidate leaves, one of them gets the next offer.
            var emails = await _ownershipRepository.ExecuteWithLocksAsync(
                async () => new RowLocks([organisationId], [requesterId, .. await _ownershipRepository.GetManagerIdsAsync([organisationId])]),
                () => LeaveAsync(organisationId, requesterId));
            emails.ForEach(_emailQueue.Enqueue);
        }

        private async Task<List<QueuedEmail>> LeaveAsync(int organisationId, int requesterId)
        {
            var organisation = await _organisationRepository.GetOrganisationByIdAsync(organisationId)
                ?? throw new KeyNotFoundException("Organisation not found");
            var membership = organisation.Members.FirstOrDefault(m => m.MemberId == requesterId);
            if (membership == null)
                throw new KeyNotFoundException("You are not a member of this organisation.");

            if (organisation.OwnerId == requesterId)
                throw new InvalidOperationException("The owner cannot leave the organisation. Consider transferring ownership or deleting the organisation.");

            _organisationRepository.RemoveMember(membership);
            await _organisationRepository.SaveChangesAsync();

            List<QueuedEmail> emails = [];
            if (await _ownershipRepository.FindPendingOfferAsync(organisationId) is { } offer && offer.CandidateId == requesterId)
                await _transferProcess.CloseAndContinueAsync(offer, organisation, OwnershipOfferStatus.Cancelled,
                    AuditActor.From(offer.Candidate, _currentUserService), emails);
            return emails;
        }

        public async Task<PagedResponseDTO<OrganisationSummaryDTO>> GetOrganisationsAsync(OrganisationFilterDTO filter, int requesterId)
        {
            var page = Math.Clamp(filter.Page, 1, PaginationConstants.MaxPage);
            var pageSize = filter.PageSize <= 0 ? 20 : Math.Clamp(filter.PageSize, 1, 100);

            var result = await _organisationRepository.GetPagedAsync(filter.Search, filter.Type, page, pageSize);

            return new PagedResponseDTO<OrganisationSummaryDTO>
            {
                Items = await ToMarkedSummariesAsync(result.Items, requesterId),
                TotalCount = result.TotalCount,
                Page = page,
                PageSize = pageSize,
                TotalPages = result.TotalCount == 0 ? 0 : (int)Math.Ceiling(result.TotalCount / (double)pageSize)
            };
        }
        #endregion

        #region Authorized Methods
        public async Task<OrganisationDetailsDTO> CreateOrganisationAsync(CreateOrganisationDTO createDto, int requesterId, Roles requesterRole)
        {
            ValidateLogo(createDto.OrganisationLogo);
            var visibility = ParseVisibility(createDto.Visibility);
            var subscriptionType = ParseSubscriptionType(createDto.SubscriptionType);
            ValidatePricing(subscriptionType, createDto.MonthlyPrice, createDto.YearlyPrice);

            var organisation = new Organisation
            {
                OrganisationName = createDto.OrganisationName,
                OrganisationLogo = createDto.OrganisationLogo,
                OrganisationDescription = createDto.OrganisationDescription,
                OwnerId = requesterId,
                Visibility = visibility,
                Type = string.IsNullOrWhiteSpace(createDto.Type) ? "NoneAdded" : createDto.Type,
                SubscriptionType = subscriptionType,
                MonthlyPrice = createDto.MonthlyPrice,
                YearlyPrice = createDto.YearlyPrice,
                Latitude = createDto.Latitude,
                Longitude = createDto.Longitude,
            };

            organisation.Members.Add(new OrganisationMember
            {
                MemberId = requesterId,
                Role = OrganisationMemberRole.Owner,
                PaymentStatus = MemberSubscriptionStatus.Paid,
                JoinedAt = DateTime.UtcNow
            });

            // The lock makes simultaneous requests of one account wait, so each count includes the previous insert, and an
            // account that is being deleted cannot get an organisation that nobody would take over.
            await _organisationRepository.ExecuteWithUserLockAsync(requesterId, async () =>
            {
                if (!OrganisationRolePolicy.CanBecomeOwner(await EnsureActiveAccountAsync(requesterId)))
                    throw new InvalidOperationException("Owners need two-factor authentication. Turn it on, and then create the organisation.");
                if (requesterRole != Roles.Admin && await _organisationRepository.CountOwnedByUserAsync(requesterId) >= MaxOwnedOrganisations)
                    throw new InvalidOperationException(
                        $"You can own up to {MaxOwnedOrganisations} organisations. Delete one or transfer its ownership before creating another.");

                await _organisationRepository.AddAsync(organisation);
                await _organisationRepository.SaveChangesAsync();
            });

            return await GetOrganisationByIdAsync(organisation.Id, requesterId);
        }

        public Task UpdateOrganisationAsync(int id, UpdateOrganisationDTO updateDto, int requesterId, Roles requesterRole) => ChangeAsync(id, async organisation =>
        {
            var rights = await EnsureCanAsync(OrganisationAction.EditDetails, organisation, requesterId, requesterRole);
            if (updateDto.OrganisationLogo != organisation.OrganisationLogo)
                ValidateLogo(updateDto.OrganisationLogo);

            var visibility = ParseVisibility(updateDto.Visibility);
            var subscriptionType = ParseSubscriptionType(updateDto.SubscriptionType);

            // PUT replaces every field, so the request always contains these values, also from people who may not change them.
            var changesTerms = (visibility, subscriptionType, updateDto.MonthlyPrice, updateDto.YearlyPrice)
                != (organisation.Visibility, organisation.SubscriptionType, organisation.MonthlyPrice, organisation.YearlyPrice);
            if (changesTerms && !rights.Can(OrganisationAction.EditTerms))
                throw new UnauthorizedAccessException(
                    "Your role does not allow changing the visibility, plan or prices. If you did not change them, reload the page and try again.");
            ValidatePricing(subscriptionType, updateDto.MonthlyPrice, updateDto.YearlyPrice);

            organisation.OrganisationName = updateDto.OrganisationName;
            organisation.OrganisationLogo = updateDto.OrganisationLogo;
            organisation.OrganisationDescription = updateDto.OrganisationDescription;
            organisation.Visibility = visibility;
            organisation.Type = string.IsNullOrWhiteSpace(updateDto.Type) ? "NoneAdded" : updateDto.Type;
            organisation.SubscriptionType = subscriptionType;
            organisation.MonthlyPrice = updateDto.MonthlyPrice;
            organisation.YearlyPrice = updateDto.YearlyPrice;
            organisation.Latitude = updateDto.Latitude;
            organisation.Longitude = updateDto.Longitude;
        });

        public Task DeleteOrganisationAsync(int id, int requesterId, Roles requesterRole) => ChangeAndSendAsync(id, async (organisation, emails) =>
        {
            await EnsureCanAsync(OrganisationAction.Delete, organisation, requesterId, requesterRole);
            // The offer is deleted with the organisation. The owner knows, so only the candidate is told.
            if (await _ownershipRepository.FindPendingOfferAsync(id) is { } offer)
                emails.Add(OwnershipTransferProcess.BuildCandidateResultEmail(offer.Candidate, organisation, OwnershipOfferStatus.Cancelled));
            _organisationRepository.Remove(organisation);
        });

        public Task RemoveFromOrganisationAsync(int organisationId, int requesterId, Roles requesterRole, int memberToRemoveId) => ChangeAndSendAsync(organisationId, async (organisation, emails) =>
        {
            var rights = await EnsureCanAsync(OrganisationAction.RemoveMembers, organisation, requesterId, requesterRole);

            if (memberToRemoveId == requesterId)
                throw new InvalidOperationException("You cannot remove yourself from the organisation.");
            if (organisation.OwnerId == memberToRemoveId)
                throw new InvalidOperationException("You cannot remove the owner from the organisation.");

            var membership = organisation.Members.FirstOrDefault(m => m.MemberId == memberToRemoveId);
            if (membership == null)
                throw new InvalidOperationException(NotAMemberMessage);
            if (!rights.RemovableRoles.Contains(membership.Role))
                throw new UnauthorizedAccessException($"Your role does not allow removing a member with the role {membership.Role}.");

            _organisationRepository.RemoveMember(membership);
            if (await _ownershipRepository.FindPendingOfferAsync(organisationId) is { } offer && offer.CandidateId == memberToRemoveId)
                await _transferProcess.CloseAndContinueAsync(offer, organisation, OwnershipOfferStatus.Cancelled, CreateActor(requesterId), emails);
        });

        /// <summary>Only makes an offer. The ownership changes when the member accepts it: see OwnershipOfferService.</summary>
        public Task OfferOwnershipAsync(int organisationId, int requesterId, Roles requesterRole, int newOwnerId) =>
            // The new owner is locked too, so the account cannot be deleted at the same moment.
            ChangeAndSendAsync(organisationId, lockedUserId: newOwnerId, change: async (organisation, emails) =>
            {
                await EnsureCanAsync(OrganisationAction.TransferOwnership, organisation, requesterId, requesterRole);

                if (newOwnerId == organisation.OwnerId)
                    throw new InvalidOperationException("The new owner is already the owner of the organisation.");

                // A deleted account is hidden, so it gets the same answer as someone who is not a member.
                if (organisation.Members.All(m => m.MemberId != newOwnerId)
                    || await _userRepository.FindByIdAsync(newOwnerId) is not { DeactivatedAt: null } newOwner)
                    throw new InvalidOperationException(NotAMemberMessage);
                // Whether they have MFA is checked when they accept. The owner does not learn it here.
                await _transferProcess.OfferTransferAsync(organisation, newOwner, CreateActor(requesterId), emails);
            });
        #endregion

        #region Member Roles
        public async Task<List<AssignableRoleDTO>> GetAssignableRolesAsync(int organisationId, int requesterId, Roles requesterRole)
        {
            var organisation = await _organisationRepository.GetOrganisationByIdAsync(organisationId)
                ?? throw new KeyNotFoundException("Organisation not found");
            var rights = await EnsureCanAssignRolesAsync(organisation, requesterId, requesterRole);

            return rights.AssignableRoles.Select(role => new AssignableRoleDTO
            {
                Role = role.ToString(),
                Description = OrganisationRolePolicy.For(role).Description,
                RequiresMfa = OrganisationRolePolicy.For(role).RequiresMfa
            }).ToList();
        }

        public async Task ChangeMemberRoleAsync(int organisationId, int requesterId, Roles requesterRole, int memberId, string role)
        {
            QueuedEmail? email = null;

            // Locking the member too makes turning off MFA wait, so it always sees the new role.
            await ChangeAsync(organisationId, lockedUserId: memberId, change: async organisation =>
            {
                var rights = await EnsureCanAssignRolesAsync(organisation, requesterId, requesterRole);

                var newRole = ParseName<OrganisationMemberRole>(role)
                    ?? throw new ArgumentException($"Invalid role: '{role}'.");
                if (newRole == OrganisationMemberRole.Owner)
                    throw new ArgumentException("The role Owner cannot be assigned. Transfer the ownership instead.");
                if (memberId == requesterId)
                    throw new InvalidOperationException("You cannot change your own role.");

                var membership = organisation.Members.FirstOrDefault(m => m.MemberId == memberId)
                    ?? throw new InvalidOperationException(NotAMemberMessage);
                if (await _userRepository.FindByIdAsync(memberId) is not { DeactivatedAt: null } member)
                    throw new InvalidOperationException(NotAMemberMessage);
                // The current role counts too: whoever may not give a role may not take it away either.
                if (!rights.AssignableRoles.Contains(newRole) || !rights.AssignableRoles.Contains(membership.Role))
                    throw new UnauthorizedAccessException("Your role does not allow this change.");

                if (membership.Role == newRole)
                    return;

                await _auditLogRepository.AddAsync(CreateRoleAudit(organisation, member, membership.Role, newRole, requesterId));
                membership.Role = newRole;

                var rules = OrganisationRolePolicy.For(newRole);
                var isWaitingForMfa = rules.RequiresMfa && member.MfaEnabledAt == null;
                if (isWaitingForMfa) // The email below already says it, so the first reminder comes one interval later.
                    await _mfaRepository.MarkRemindedAsync(memberId, _time.Now());
                email = new QueuedEmail(member.Email, OrganisationRoleChangedEmail.Subject, OrganisationRoleChangedEmail.BuildHtml(
                    member.Name, organisation.OrganisationName, newRole.ToString(), rules.Description, isWaitingForMfa));
            });

            // Only after the change is saved.
            if (email != null)
                _emailQueue.Enqueue(email);
        }

        private Task<OrganisationRoleRules> EnsureCanAssignRolesAsync(Organisation organisation, int requesterId, Roles requesterRole)
        {
            EnsureCanView(organisation.Visibility, organisation.Status, OrganisationSuspension.IsSuspended(organisation),
                isOwner: organisation.OwnerId == requesterId, isMember: GetRoleOf(organisation, requesterId) != null);
            return EnsureCanAsync(OrganisationAction.AssignRoles, organisation, requesterId, requesterRole);
        }

        /// <summary>The automatic audit entry has only the number of the role, so this one says what happened.</summary>
        private AuditLog CreateRoleAudit(Organisation organisation, User member, OrganisationMemberRole oldRole, OrganisationMemberRole newRole, int requesterId)
        {
            string Serialize(OrganisationMemberRole role) =>
                JsonSerializer.Serialize(new { MemberId = member.Id, Member = member.Username, Role = role.ToString() });

            return new AuditLog
            {
                EntityName = nameof(Organisation),
                EntityId = organisation.Id.ToString(),
                Action = AuditAction.OrganisationRoleChanged,
                UserId = requesterId,
                Username = _currentUserService.Username ?? string.Empty,
                IpAddress = _currentUserService.IpAddress,
                Timestamp = DateTime.UtcNow,
                OldValues = Serialize(oldRole),
                NewValues = Serialize(newRole)
            };
        }

        /// <summary>Only the owner sees who waits for MFA, and everyone else only themselves.</summary>
        private async Task MarkWaitingForMfaAsync(List<OrganisationMemberDTO> members, int requesterId, bool isOwner)
        {
            var visible = members
                .Where(m => isOwner || m.MemberId == requesterId)
                .Where(m => OrganisationRolePolicy.RolesRequiringMfa.Any(role => role.ToString() == m.Role))
                .ToList();
            if (visible.Count == 0)
                return;

            var withoutMfa = await _mfaRepository.FindUsersWithoutMfaAsync(visible.Select(m => m.MemberId).ToList());
            foreach (var member in visible.Where(m => withoutMfa.Contains(m.MemberId)))
                member.IsWaitingForMfa = true;
        }
        #endregion

        #region Helper Methods
        private const string NotAMemberMessage = "The specified user is not a member of this organisation.";

        /// <summary>
        /// Changes and saves an organisation while its row is locked, so simultaneous changes run one after another
        /// and each checks the current roles. Without it, a transfer and a role change could both succeed, and the new
        /// owner would lose the role Owner.
        /// </summary>
        private Task ChangeAsync(int organisationId, Func<Organisation, Task> change, int? lockedUserId = null) =>
            _organisationRepository.ExecuteWithOrganisationLockAsync(organisationId, lockedUserId, async () =>
            {
                var organisation = await _organisationRepository.GetOrganisationByIdAsync(organisationId)
                    ?? throw new KeyNotFoundException("Organisation not found");
                await change(organisation);
                await _organisationRepository.SaveChangesAsync();
            });

        /// <summary>The same, and sends the collected emails only after the change is saved.</summary>
        private async Task ChangeAndSendAsync(int organisationId, Func<Organisation, List<QueuedEmail>, Task> change, int? lockedUserId = null)
        {
            List<QueuedEmail> emails = [];
            await ChangeAsync(organisationId, organisation => change(organisation, emails), lockedUserId);
            emails.ForEach(_emailQueue.Enqueue);
        }

        private AuditActor CreateActor(int requesterId) => new(requesterId, _currentUserService.Username ?? string.Empty, _currentUserService.IpAddress);

        private static OrganisationMemberRole? GetRoleOf(Organisation organisation, int userId)
        {
            return organisation.OwnerId == userId
                ? OrganisationMemberRole.Owner
                : organisation.Members.FirstOrDefault(m => m.MemberId == userId)?.Role;
        }

        /// <summary>A hidden private organisation, and a suspended one, gets the same answer as one that does not exist.</summary>
        private static void EnsureCanView(OrganisationVisibility visibility, OrganisationStatus status, bool isSuspended, bool isOwner, bool isMember)
        {
            if ((visibility != OrganisationVisibility.Public || isSuspended) && !isMember)
                throw new KeyNotFoundException("Organisation not found");
            if (status != OrganisationStatus.Active && !isOwner)
                throw new InvalidOperationException("This organisation is not active.");
        }

        private async Task<bool> HasMfaAsync(int userId) => (await _mfaRepository.FindUsersWithoutMfaAsync([userId])).Count == 0;

        /// <summary>
        /// Checks an action against the current role and MFA state in the database, and returns everything the requester
        /// may do.
        /// </summary>
        private async Task<OrganisationRoleRules> EnsureCanAsync(OrganisationAction action, Organisation organisation, int requesterId, Roles requesterRole)
        {
            var role = GetRoleOf(organisation, requesterId);
            if (role != OrganisationMemberRole.Owner && requesterRole == Roles.Admin)
            {
                if (!OrganisationRolePolicy.Administrator.Can(action))
                    throw NotAllowed();
                EnsureNotSuspended(organisation);
                return OrganisationRolePolicy.Administrator;
            }
            if (role is not { } memberRole || !OrganisationRolePolicy.For(memberRole).Can(action))
                throw NotAllowed();
            EnsureNotSuspended(organisation);

            var rights = OrganisationRolePolicy.GetEffective(memberRole,
                hasMfa: OrganisationRolePolicy.For(memberRole).RequiresMfa && await HasMfaAsync(requesterId));
            if (!rights.Can(action))
                throw new UnauthorizedAccessException($"Turn on two-factor authentication to use the rights of the role {memberRole}.");
            if (organisation.Status != OrganisationStatus.Active && !rights.WorksWhileInactive)
                throw new InvalidOperationException("This organisation is not active.");
            return rights;

            static UnauthorizedAccessException NotAllowed() => new("You do not have permission to do this in this organisation.");
        }

        /// <summary>Applies to everyone, also to administrators.</summary>
        private static void EnsureNotSuspended(Organisation organisation)
        {
            if (OrganisationSuspension.IsSuspended(organisation))
                throw new InvalidOperationException(OrganisationSuspension.Message);
        }

        /// <summary>The session was valid when the request started, but the account may have been deleted since. Call it while the user is locked.</summary>
        private async Task<User> EnsureActiveAccountAsync(int userId) =>
            await _userRepository.FindByIdAsync(userId) is { DeactivatedAt: null } user
                ? user
                : throw new UnauthorizedAccessException("This account is no longer active.");

        /// <summary>Accepts only the name of a value, never its number.</summary>
        private static T? ParseName<T>(string? text) where T : struct, Enum
        {
            var name = Enum.GetNames<T>().FirstOrDefault(n => n.Equals(text?.Trim(), StringComparison.OrdinalIgnoreCase));
            return name == null ? null : Enum.Parse<T>(name);
        }

        private static OrganisationVisibility ParseVisibility(string? visibility) => ParseName<OrganisationVisibility>(visibility)
            ?? throw new ArgumentException($"Invalid visibility value: '{visibility}'. Expected 'Public' or 'Private'.");

        private static OrganisationSubscriptionType ParseSubscriptionType(string? subscriptionType) => ParseName<OrganisationSubscriptionType>(subscriptionType)
            ?? throw new ArgumentException($"Invalid subscription type value: '{subscriptionType}'. Expected 'Free' or 'Paid'.");

        private static void ValidatePricing(OrganisationSubscriptionType subscriptionType, decimal? monthlyPrice, decimal? yearlyPrice)
        {
            if (subscriptionType == OrganisationSubscriptionType.Paid
                && monthlyPrice.GetValueOrDefault() <= 0
                && yearlyPrice.GetValueOrDefault() <= 0)
            {
                throw new ArgumentException("Paid organisations must have a monthly or yearly price greater than zero.");
            }

            if (subscriptionType == OrganisationSubscriptionType.Free && (monthlyPrice.HasValue || yearlyPrice.HasValue))
            {
                throw new ArgumentException("Free organisations must not specify monthly or yearly prices.");
            }
        }

        private static void ValidateLogo(string? logo)
        {
            if (!string.IsNullOrEmpty(logo) && !logo.StartsWith(LogoUrlPrefix, StringComparison.Ordinal))
                throw new ArgumentException("Invalid logo.");
        }
        #endregion

        #region DTO Conversion Methods
        /// <summary>Marks the organisations where the requester's own role waits for MFA. Visitors have the ID 0 and no roles.</summary>
        private async Task<List<OrganisationSummaryDTO>> ToMarkedSummariesAsync(List<OrganisationSummaryProjectionDTO> organisations, int requesterId)
        {
            var summaries = organisations.Select(ToSummaryDTO).ToList();
            if (requesterId == 0 || summaries.Count == 0)
                return summaries;

            var withRole = await _organisationRepository.FindWithRoleAsync(requesterId, OrganisationRolePolicy.RolesRequiringMfa, summaries.Select(s => s.Id).ToList());
            if (withRole.Count > 0 && !await HasMfaAsync(requesterId))
                foreach (var summary in summaries.Where(s => withRole.Contains(s.Id)))
                    summary.IsWaitingForMfa = true;
            return summaries;
        }

        private static OrganisationSummaryDTO ToSummaryDTO(OrganisationSummaryProjectionDTO organisation)
        {
            return new OrganisationSummaryDTO
            {
                Id = organisation.Id,
                OrganisationName = organisation.OrganisationName,
                OrganisationLogo = organisation.OrganisationLogo,
                OrganisationDescription = organisation.OrganisationDescription,
                Type = organisation.Type,
                Visibility = organisation.Visibility.ToString(),
                MembersCount = organisation.MembersCount,
                AverageRating = organisation.AverageRating,
                RatingsCount = organisation.RatingsCount,
                DistanceKm = organisation.DistanceKm
            };
        }
        private static OrganisationDetailsDTO ToDetailsDTO(Organisation organisation, OrganisationMemberRole? myRole, bool isWaitingForMfa, int membersCount)
        {
            var isSuspended = OrganisationSuspension.IsSuspended(organisation);
            return new OrganisationDetailsDTO
            {
                Id = organisation.Id,
                OrganisationName = organisation.OrganisationName,
                OrganisationLogo = organisation.OrganisationLogo,
                OrganisationDescription = organisation.OrganisationDescription,
                OwnerId = isSuspended ? null : organisation.OwnerId,
                IsMember = myRole != null,
                MyRole = myRole?.ToString(),
                IsWaitingForMfa = isWaitingForMfa,
                OwnerUsername = isSuspended ? null : organisation.Owner.Username,
                IsSuspended = isSuspended,
                SuspendedUntil = OrganisationSuspension.GetEnd(organisation)?.AsUtc(),
                Visibility = organisation.Visibility.ToString(),
                Status = organisation.Status.ToString(),
                Type = organisation.Type,
                SubscriptionType = organisation.SubscriptionType.ToString(),
                MonthlyPrice = organisation.MonthlyPrice,
                YearlyPrice = organisation.YearlyPrice,
                MembersCount = membersCount,
                AverageRating = organisation.AverageRating,
                RatingsCount = organisation.RatingsCount,
                Latitude = organisation.Latitude,
                Longitude = organisation.Longitude,
                CreatedAt = organisation.CreatedAt.AsUtc()
            };
        }
        #endregion
    }
}
