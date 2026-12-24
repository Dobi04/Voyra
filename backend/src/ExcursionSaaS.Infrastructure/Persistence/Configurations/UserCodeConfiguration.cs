using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations
{
    public class UserCodeConfiguration : IEntityTypeConfiguration<UserCode>
    {
        public void Configure(EntityTypeBuilder<UserCode> builder)
        {
            builder.ToTable("UserCode");

            builder.HasKey(c => c.Id);
            builder.Property(c => c.Purpose).HasConversion<string>().HasMaxLength(30).IsRequired();
            builder.Property(c => c.CodeHash).IsRequired().HasMaxLength(255);

            builder.HasOne(c => c.User)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // A new code replaces the previous one, so there is at most one for each action.
            builder.HasIndex(c => new { c.UserId, c.Purpose }).IsUnique();
        }
    }
}
