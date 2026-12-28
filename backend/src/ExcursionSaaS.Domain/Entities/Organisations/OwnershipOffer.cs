using ExcursionSaaS.Domain.Enums.Organisations;

namespace ExcursionSaaS.Domain.Entities
{
    /// <summary>Asks one member to take over an organisation whose owner deleted their account.</summary>
    public class OwnershipOffer
    {
        public int Id { get; set; }
        public int OrganisationId { get; set; }
        public Organisation Organisation { get; set; } = null!;
        public int CandidateId { get; set; }
        public User Candidate { get; set; } = null!;
        /// <summary>The owner chose this member, so the role does not matter. Otherwise only a Manager can take over.</summary>
        public bool IsChosenByOwner { get; set; }
        public OwnershipOfferStatus Status { get; set; } = OwnershipOfferStatus.Pending;
        public DateTime CreatedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public DateTime? ReminderSentAt { get; set; }
        /// <summary>When it was accepted, declined, cancelled or found expired.</summary>
        public DateTime? ClosedAt { get; set; }
    }
}
