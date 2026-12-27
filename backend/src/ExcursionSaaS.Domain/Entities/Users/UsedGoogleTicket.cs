namespace ExcursionSaaS.Domain.Entities
{
    /// <summary>
    /// A ticket from a Google cookie that has been used. Deleting a cookie does not stop a copy of it, so the
    /// identifier is kept until the ticket would have expired.
    /// </summary>
    public class UsedGoogleTicket
    {
        public string Id { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; }
    }
}
