using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Domain.Entities
{
    /// <summary>A single-use code sent by email to confirm one action of one user. Only its hash is stored.</summary>
    public class UserCode
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public User User { get; set; } = null!;
        public UserCodePurpose Purpose { get; set; }
        public string CodeHash { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; }
        public int Attempts { get; set; }
        public DateTime LastSentAt { get; set; }

        // Limits how many codes are sent in one period.
        public int SentCount { get; set; }
        public DateTime PeriodStartedAt { get; set; }
    }
}
