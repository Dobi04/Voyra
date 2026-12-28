using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExcursionSaaS.Infrastructure.Persistence
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        #region Entity Sets
        public DbSet<User> Users => Set<User>();
        public DbSet<UserCode> UserCodes => Set<UserCode>();
        public DbSet<UserMfa> UserMfas => Set<UserMfa>();
        public DbSet<MfaRecoveryCode> MfaRecoveryCodes => Set<MfaRecoveryCode>();
        public DbSet<UserPasswordAttempt> UserPasswordAttempts => Set<UserPasswordAttempt>();
        public DbSet<UsedGoogleTicket> UsedGoogleTickets => Set<UsedGoogleTicket>();
        public DbSet<PendingUserRegistration> PendingUserRegistrations => Set<PendingUserRegistration>();

        public DbSet<Organisation> Organisations => Set<Organisation>();
        public DbSet<OrganisationMember> OrganisationMembers => Set<OrganisationMember>();

        public DbSet<OwnershipOffer> OwnershipOffers => Set<OwnershipOffer>();

        public DbSet<Event> Events => Set<Event>();

        public DbSet<Notification> Notifications => Set<Notification>();

        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
        #endregion

        #region Model Configuration
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
            base.OnModelCreating(modelBuilder);
        }
        #endregion
    }
}
