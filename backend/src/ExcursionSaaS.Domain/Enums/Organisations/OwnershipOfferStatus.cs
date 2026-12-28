namespace ExcursionSaaS.Domain.Enums.Organisations
{
    /// <summary>Stored by name, so never rename a value without a data migration. Pending is also in a database column.</summary>
    public enum OwnershipOfferStatus
    {
        Pending = 0,
        Accepted = 1,
        Declined = 2,
        Expired = 3,
        /// <summary>The owner came back or withdrew it, or the candidate can no longer take over.</summary>
        Cancelled = 4
    }
}
