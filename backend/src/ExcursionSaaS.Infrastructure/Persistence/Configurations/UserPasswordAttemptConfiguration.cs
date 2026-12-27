using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations
{
    public class UserPasswordAttemptConfiguration : IEntityTypeConfiguration<UserPasswordAttempt>
    {
        public void Configure(EntityTypeBuilder<UserPasswordAttempt> builder)
        {
            builder.ToTable("UserPasswordAttempt");

            builder.HasKey(a => a.UserId);
            builder.Property(a => a.UserId).ValueGeneratedNever();

            builder.HasOne(a => a.User)
                .WithOne()
                .HasForeignKey<UserPasswordAttempt>(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
