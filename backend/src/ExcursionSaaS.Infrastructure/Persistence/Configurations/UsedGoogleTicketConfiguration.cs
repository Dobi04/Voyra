using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations
{
    public class UsedGoogleTicketConfiguration : IEntityTypeConfiguration<UsedGoogleTicket>
    {
        private const int IdLength = 32;

        public void Configure(EntityTypeBuilder<UsedGoogleTicket> builder)
        {
            builder.ToTable("UsedGoogleTicket");

            builder.HasKey(t => t.Id);
            builder.Property(t => t.Id).HasMaxLength(IdLength).HasCharSet("ascii").UseCollation("ascii_bin");
            builder.HasIndex(t => t.ExpiresAt);
        }
    }
}
