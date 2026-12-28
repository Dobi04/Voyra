namespace ExcursionSaaS.Application.DTOs.OrganisationDTOs
{
    public class OwnershipOfferDTO
    {
        public int Id { get; set; }
        public int OrganisationId { get; set; }
        public string OrganisationName { get; set; } = string.Empty;
        public string OrganisationLogo { get; set; } = string.Empty;
        /// <summary>The name of an OwnershipOfferKind.</summary>
        public string Kind { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; }
    }
}
