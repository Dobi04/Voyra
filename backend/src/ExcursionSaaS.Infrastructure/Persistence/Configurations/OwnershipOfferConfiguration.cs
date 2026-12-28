using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations
{
    public class OwnershipOfferConfiguration : IEntityTypeConfiguration<OwnershipOffer>
    {
        private const string PendingOrganisationId = "PendingOrganisationId";

        public void Configure(EntityTypeBuilder<OwnershipOffer> builder)
        {
            builder.ToTable("OwnershipOffer");

            builder.HasKey(o => o.Id);
            builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
            builder.Property(o => o.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();

            builder.HasOne(o => o.Organisation)
                .WithMany()
                .HasForeignKey(o => o.OrganisationId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(o => o.Candidate)
                .WithMany()
                .HasForeignKey(o => o.CandidateId)
                .OnDelete(DeleteBehavior.Cascade);

            // An organisation can have only one open offer. Closed ones have NULL here, which a unique index allows many times.
            builder.Property<int?>(PendingOrganisationId)
                .HasComputedColumnSql("CASE WHEN `Status` = 'Pending' THEN `OrganisationId` END", stored: false);
            builder.HasIndex(PendingOrganisationId).IsUnique();

            builder.HasIndex(o => new { o.Status, o.ExpiresAt });
        }
    }
}
