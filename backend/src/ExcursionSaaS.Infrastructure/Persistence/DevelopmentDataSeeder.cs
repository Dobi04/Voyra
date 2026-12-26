using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Organisations;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.EntityFrameworkCore;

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
        public const string OwnerUsername = "seed-owner";
        public const string UserUsername = "seed-user";
        public const string DriverUsername = "seed-driver";

        public const string FreeOrganisationName = "Seed Free Tours";
        public const string PaidOrganisationName = "Seed Paid Tours";
        public const string PrivateOrganisationName = "Seed Private Club";

        private const int MinPasswordLength = 8;

        private readonly AppDbContext _dbContext;
        private readonly IPasswordHasher _passwordHasher;

        public DevelopmentDataSeeder(AppDbContext dbContext, IPasswordHasher passwordHasher)
        {
            _dbContext = dbContext;
            _passwordHasher = passwordHasher;
        }
        #endregion

        #region Seeding
        public async Task SeedAsync(string? password, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
                throw new InvalidOperationException($"Seed:Password must have at least {MinPasswordLength} characters.");

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            await EnsureUserAsync(AdminUsername, "Admin", Roles.Admin, password, cancellationToken);
            var owner = await EnsureUserAsync(OwnerUsername, "Owner", Roles.User, password, cancellationToken);
            var user = await EnsureUserAsync(UserUsername, "User", Roles.User, password, cancellationToken);
            var driver = await EnsureUserAsync(DriverUsername, "Driver", Roles.User, password, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);

            await EnsureOrganisationAsync(new Organisation
            {
                OrganisationName = FreeOrganisationName,
                OrganisationDescription = "Public and free. Has an owner, a participant and a driver.",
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

        private async Task EnsureOrganisationAsync(Organisation organisation, User owner, CancellationToken cancellationToken)
        {
            var exists = await _dbContext.Organisations
                .AnyAsync(o => o.OwnerId == owner.Id && o.OrganisationName == organisation.OrganisationName, cancellationToken);
            if (exists)
                return;

            organisation.OwnerId = owner.Id;
            organisation.Members.Add(CreateMember(owner, OrganisationMemberRole.Owner, MemberSubscriptionStatus.Paid));
            _dbContext.Organisations.Add(organisation);
        }

        private static OrganisationMember CreateMember(User member, OrganisationMemberRole role, MemberSubscriptionStatus paymentStatus)
            => new() { MemberId = member.Id, Role = role, PaymentStatus = paymentStatus };
        #endregion
    }
}
