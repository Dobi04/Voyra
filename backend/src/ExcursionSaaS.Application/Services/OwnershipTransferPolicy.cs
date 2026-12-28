namespace ExcursionSaaS.Application.Services;

/// <summary>The only place with the limits of a manual transfer. AccountDeletionPolicy has those of a deleted account.</summary>
public static class OwnershipTransferPolicy
{
    /// <summary>How long the new owner can answer.</summary>
    public static readonly TimeSpan OfferPeriod = TimeSpan.FromDays(7);

    /// <summary>Every offer sends emails, also when it is withdrawn right away, so an organisation can make only a few.</summary>
    public const int MaxOffers = 3;
    public static readonly TimeSpan MaxOffersWindow = TimeSpan.FromHours(24);
}
