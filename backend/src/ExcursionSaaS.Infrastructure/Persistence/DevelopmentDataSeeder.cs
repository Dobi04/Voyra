using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OtpNet;

namespace ExcursionSaaS.Infrastructure.Persistence
{
    /// <summary>
    /// Creates accounts for every account and organisation role, and a few organisations for local testing.
    /// It only adds missing records, so it is safe to run on every start.
    /// </summary>
    public class DevelopmentDataSeeder
    {
        #region Constants and Constructor
        public const string AdminUsername = "seed-admin";
        public const string AdminWithoutMfaUsername = "seed-admin-no-mfa";
        public const string OwnerUsername = "seed-owner";
        public const string OwnerWithoutMfaUsername = "seed-owner-no-mfa";
        public const string UserUsername = "seed-user";
        public const string DriverUsername = "seed-driver";
        public const string ManagerUsername = "seed-manager";
        public const string ManagerWithoutMfaUsername = "seed-manager-no-mfa";
        public const string OrganiserUsername = "seed-organiser";
        public const string GuideUsername = "seed-guide";

        public const string FreeOrganisationName = "Seed Free Tours";
        public const string PaidOrganisationName = "Seed Paid Tours";
        public const string PrivateOrganisationName = "Seed Private Club";
        public const string BlockedOwnerOrganisationName = "Seed Blocked Tours";

        private const int MinPasswordLength = 8;
        private const int MinMfaKeyBytes = 16;

        private readonly AppDbContext _dbContext;
        private readonly IPasswordHasher _passwordHasher;
        private readonly ISecretProtector _secretProtector;
        private readonly ILogger<DevelopmentDataSeeder> _logger;

        public DevelopmentDataSeeder(AppDbContext dbContext, IPasswordHasher passwordHasher, ISecretProtector secretProtector, ILogger<DevelopmentDataSeeder> logger)
        {
            _dbContext = dbContext;
            _passwordHasher = passwordHasher;
            _secretProtector = secretProtector;
            _logger = logger;
        }
        #endregion

        #region Seeding
        /// <param name="mfaKey">
        /// The key that seed-admin, seed-owner and seed-manager use in an authenticator app. Without it, the first two can only
        /// set up MFA, and the third one has no rights, like the accounts with "no-mfa" in the name.
        /// </param>
        public async Task SeedAsync(string? password, string? mfaKey = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
                throw new InvalidOperationException($"Seed:Password must have at least {MinPasswordLength} characters.");
            var mfaSecret = ParseMfaKey(mfaKey);
            if (mfaSecret == null)
                _logger.LogWarning("Seed:MfaKey is empty, so {Admin} and {Owner} can only set up two-factor authentication. See docs/testing.md.", AdminUsername, OwnerUsername);

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            var admin = await EnsureUserAsync(AdminUsername, "Admin", Roles.Admin, password, cancellationToken);
            await EnsureUserAsync(AdminWithoutMfaUsername, "Admin", Roles.Admin, password, cancellationToken);
            var ownerWithoutMfa = await EnsureUserAsync(OwnerWithoutMfaUsername, "Owner", Roles.User, password, cancellationToken);
            var owner = await EnsureUserAsync(OwnerUsername, "Owner", Roles.User, password, cancellationToken);
            var user = await EnsureUserAsync(UserUsername, "User", Roles.User, password, cancellationToken);
            var driver = await EnsureUserAsync(DriverUsername, "Driver", Roles.User, password, cancellationToken);
            var manager = await EnsureUserAsync(ManagerUsername, "Manager", Roles.User, password, cancellationToken);
            var addedLater = new (User User, OrganisationMemberRole Role)[]
            {
                (manager, OrganisationMemberRole.Manager),
                (await EnsureUserAsync(ManagerWithoutMfaUsername, "Manager", Roles.User, password, cancellationToken), OrganisationMemberRole.Manager),
                (await EnsureUserAsync(OrganiserUsername, "Organiser", Roles.User, password, cancellationToken), OrganisationMemberRole.Organiser),
                (await EnsureUserAsync(GuideUsername, "Guide", Roles.User, password, cancellationToken), OrganisationMemberRole.Guide)
            };
            var newUsers = _dbContext.ChangeTracker.Entries<User>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToHashSet();
            await _dbContext.SaveChangesAsync(cancellationToken);
            foreach (var account in new[] { admin, owner, manager })
                await EnsureMfaAsync(account, mfaSecret, cancellationToken);

            var isFreeOrganisationNew = await EnsureOrganisationAsync(new Organisation
            {
                OrganisationName = FreeOrganisationName,
                OrganisationDescription = "Public and free. Has a member with every role.",
                Type = "Hiking",
                Visibility = OrganisationVisibility.Public,
                SubscriptionType = OrganisationSubscriptionType.Free,
                Latitude = 44.8125,
                Longitude = 20.4612,
                Members =
                {
                    CreateMember(user, OrganisationMemberRole.Participant, MemberSubscriptionStatus.Free),
                    CreateMember(driver, OrganisationMemberRole.Driver, MemberSubscriptionStatus.Free)
                }
            }, owner, cancellationToken);

            await EnsureOrganisationAsync(new Organisation
            {
                OrganisationName = PaidOrganisationName,
                OrganisationDescription = "Public and paid. Joining it creates a pending payment.",
                Type = "City break",
                Visibility = OrganisationVisibility.Public,
                SubscriptionType = OrganisationSubscriptionType.Paid,
                MonthlyPrice = 10m,
                YearlyPrice = 100m,
                Latitude = 45.2671,
                Longitude = 19.8335
            }, owner, cancellationToken);

            await EnsureOrganisationAsync(new Organisation
            {
                OrganisationName = PrivateOrganisationName,
                OrganisationDescription = "Private. Only its members and owner can see it.",
                Type = "Club",
                Visibility = OrganisationVisibility.Private,
                SubscriptionType = OrganisationSubscriptionType.Free
            }, owner, cancellationToken);

            await EnsureOrganisationAsync(new Organisation
            {
                OrganisationName = BlockedOwnerOrganisationName,
                OrganisationDescription = "Public and free. Its owner has no two-factor authentication, so they can only set it up.",
                Type = "Hiking",
                Visibility = OrganisationVisibility.Public,
                SubscriptionType = OrganisationSubscriptionType.Free
            }, ownerWithoutMfa, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);

            // Databases that were seeded before these roles existed get them too. An existing organisation gets
            // only new accounts, so a member who was removed or got another role while testing stays that way.
            foreach (var (account, role) in addedLater.Where(a => isFreeOrganisationNew || newUsers.Contains(a.User)))
            {
                // Not Single: transferring or renaming while testing can leave two with this name.
                var freeOrganisationId = await _dbContext.Organisations
                    .Where(o => o.OwnerId == owner.Id && o.OrganisationName == FreeOrganisationName)
                    .OrderByDescending(o => o.Id)
                    .Select(o => o.Id)
                    .FirstAsync(cancellationToken);
                var member = CreateMember(account, role, MemberSubscriptionStatus.Free);
                member.OrganisationId = freeOrganisationId;
                _dbContext.OrganisationMembers.Add(member);
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        #endregion

        #region Helpers
        private async Task<User> EnsureUserAsync(string username, string surname, Roles role, string password, CancellationToken cancellationToken)
        {
            var existing = await _dbContext.Users.FirstOrDefaultAsync(u => u.Username == username, cancellationToken);
            if (existing != null)
                return existing;

            var user = new User
            {
                Name = "Seed",
                Surname = surname,
                Username = username,
                Email = $"{username}@example.test",
                PasswordHash = _passwordHasher.Hash(password),
                Role = role,
                isEmailVerified = true
            };
            _dbContext.Users.Add(user);
            return user;
        }

        private static byte[]? ParseMfaKey(string? key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return null;

            byte[]? secret;
            try { secret = Base32Encoding.ToBytes(key.Trim()); }
            catch (ArgumentException) { secret = null; }

            return secret?.Length >= MinMfaKeyBytes
                ? secret
                : throw new InvalidOperationException($"Seed:MfaKey must be a Base32 key of at least {MinMfaKeyBytes} bytes. See docs/testing.md.");
        }

        /// <summary>Works also when the key is added to the settings after the account was created.</summary>
        private async Task EnsureMfaAsync(User user, byte[]? secret, CancellationToken cancellationToken)
        {
            if (secret == null || user.MfaEnabledAt != null)
                return;

            // The row exists already when someone started the setup by hand and did not finish it.
            var mfa = await _dbContext.UserMfas.FirstOrDefaultAsync(m => m.UserId == user.Id, cancellationToken);
            if (mfa == null)
                _dbContext.UserMfas.Add(mfa = new UserMfa { UserId = user.Id });
            mfa.Secret = _secretProtector.Protect(secret, user.Id);
            mfa.PendingSecret = null;
            mfa.PendingExpiresAt = null;
            user.MfaEnabledAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        /// <summary>Returns whether the organisation was missing.</summary>
        private async Task<bool> EnsureOrganisationAsync(Organisation organisation, User owner, CancellationToken cancellationToken)
        {
            var exists = await _dbContext.Organisations
                .AnyAsync(o => o.OwnerId == owner.Id && o.OrganisationName == organisation.OrganisationName, cancellationToken);
            if (exists)
                return false;

            organisation.OwnerId = owner.Id;
            organisation.Members.Add(CreateMember(owner, OrganisationMemberRole.Owner, MemberSubscriptionStatus.Paid));
            _dbContext.Organisations.Add(organisation);
            return true;
        }

        private static OrganisationMember CreateMember(User member, OrganisationMemberRole role, MemberSubscriptionStatus paymentStatus)
            => new() { MemberId = member.Id, Role = role, PaymentStatus = paymentStatus };
        #endregion
    }
}
