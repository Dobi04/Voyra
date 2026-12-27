namespace ExcursionSaaS.Domain.Entities
{
    /// <summary>Counts wrong passwords of one account when a signed-out visitor connects Google to it.</summary>
    public class UserPasswordAttempt
    {
        public int UserId { get; set; }
        public User User { get; set; } = null!;
        public int FailedAttempts { get; set; }
        public DateTime LastAttemptAt { get; set; }
    }
}
