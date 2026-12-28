namespace ExcursionSaaS.Domain.Enums.Organisations
{
    /// <summary>Why an organisation is offered. Stored by name, so never rename a value without a data migration.</summary>
    public enum OwnershipOfferKind
    {
        /// <summary>The owner deleted the account. The organisation is suspended, and without an answer the next Manager is asked.</summary>
        OwnerLeft = 0,
        /// <summary>The owner wants to transfer it. Until it is accepted nothing changes, and nobody else is asked.</summary>
        Transfer = 1
    }
}
