namespace ExcursionSaaS.Application.DTOs.OrganisationDTOs
{
    public class OrganisationDetailsDTO
    {
        public int Id { get; set; }
        public string OrganisationName { get; set; } = string.Empty;
        public string OrganisationLogo { get; set; } = string.Empty;
        public string OrganisationDescription { get; set; } = string.Empty;
        /// <summary>Null while the organisation is suspended, together with OwnerUsername: nobody owns it then.</summary>
        public int? OwnerId { get; set; }
        public bool IsMember { get; set; }
        /// <summary>The requester's role in this organisation, or null for others.</summary>
        public string? MyRole { get; set; }
        /// <summary>The requester's own role has no additional rights until they turn on MFA.</summary>
        public bool IsWaitingForMfa { get; set; }
        public string? OwnerUsername { get; set; }
        /// <summary>The owner deleted their account and nobody has taken over yet. Everything is read-only.</summary>
        public bool IsSuspended { get; set; }
        /// <summary>When the organisation will be deleted, if nobody takes over.</summary>
        public DateTime? SuspendedUntil { get; set; }
        public string Visibility { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string SubscriptionType { get; set; } = string.Empty;
        public decimal? MonthlyPrice { get; set; }
        public decimal? YearlyPrice { get; set; }
        public int MembersCount { get; set; }
        public decimal AverageRating { get; set; }
        public int RatingsCount { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>The open offer of a manual transfer. Only the owner gets it.</summary>
        public PendingTransferDTO? PendingTransfer { get; set; }
    }

    public class PendingTransferDTO
    {
        public int OfferId { get; set; }
        public string CandidateUsername { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; }
    }
}
