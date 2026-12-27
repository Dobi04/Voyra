using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations
{
    public class MfaRecoveryCodeConfiguration : IEntityTypeConfiguration<MfaRecoveryCode>
    {
        public void Configure(EntityTypeBuilder<MfaRecoveryCode> builder)
        {
            builder.ToTable("MfaRecoveryCode");

            builder.HasKey(c => c.Id);
            builder.Property(c => c.CodeHash).IsRequired().HasMaxLength(64);

            builder.HasOne(c => c.User)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(c => new { c.UserId, c.CodeHash }).IsUnique();
        }
    }
}
