using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations
{
    public class UserMfaConfiguration : IEntityTypeConfiguration<UserMfa>
    {
        private const int EncryptedSecretMaxLength = 255;

        public void Configure(EntityTypeBuilder<UserMfa> builder)
        {
            builder.ToTable("UserMfa");

            builder.HasKey(m => m.UserId);
            builder.Property(m => m.UserId).ValueGeneratedNever();
            builder.Property(m => m.Secret).HasMaxLength(EncryptedSecretMaxLength);
            builder.Property(m => m.PendingSecret).HasMaxLength(EncryptedSecretMaxLength);
            builder.Property(m => m.Version).IsConcurrencyToken();

            builder.HasOne(m => m.User)
                .WithOne()
                .HasForeignKey<UserMfa>(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
