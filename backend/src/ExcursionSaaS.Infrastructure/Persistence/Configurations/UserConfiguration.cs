using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations
{
    public class UserConfiguration : IEntityTypeConfiguration<User>
    {
        public void Configure(EntityTypeBuilder<User> builder)
        {
            // Also stops simultaneous requests from leaving an account that nobody can sign in to.
            builder.ToTable("User", table =>
            {
                table.HasCheckConstraint("CK_User_HasSignInMethod", "`PasswordHash` IS NOT NULL OR `GoogleSubject` IS NOT NULL");
                // A deactivated account without a date would never be deleted, and one with only a date would be deleted while in use.
                table.HasCheckConstraint("CK_User_DeactivatedWithDueDate", "(`DeactivatedAt` IS NULL) = (`DeletionDueAt` IS NULL)");
            });

            builder.HasKey(u => u.Id);
            
            builder.Property(u => u.Name).IsRequired().HasMaxLength(100);
            builder.Property(u => u.Surname).IsRequired().HasMaxLength(100);
            builder.Property(u => u.Username).IsRequired().HasMaxLength(50);
            builder.Property(u => u.Email).IsRequired().HasMaxLength(100);
            builder.Property(u => u.PasswordHash).HasMaxLength(255);

            // Google's identifiers are case-sensitive, and the default collation is not.
            builder.Property(u => u.GoogleSubject).HasMaxLength(255).HasCharSet("ascii").UseCollation("ascii_bin");

            builder.Property(u => u.Role).HasConversion<string>().HasMaxLength(20).IsRequired();

            // Two simultaneous changes must not write the same number, or a session of one would survive the other.
            builder.Property(u => u.SessionVersion).IsRequired().HasDefaultValue(0).IsConcurrencyToken();

            builder.Property(u => u.isEmailVerified).IsRequired().HasDefaultValue(false);

            builder.HasIndex(u => u.Username).IsUnique();
            builder.HasIndex(u => u.Email).IsUnique();
            builder.HasIndex(u => u.GoogleSubject).IsUnique();
            // The maintenance job looks for due accounts.
            builder.HasIndex(u => u.DeletionDueAt);
        }
    }
}
