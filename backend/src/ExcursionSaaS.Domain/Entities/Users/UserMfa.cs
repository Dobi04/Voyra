namespace ExcursionSaaS.Domain.Entities
{
    /// <summary>
    /// The authenticator app of one user. MFA is on only when User.MfaEnabledAt is set; before that,
    /// this row holds an unfinished setup. Secrets are encrypted.
    /// </summary>
    public class UserMfa
    {
        public int UserId { get; set; }
        public User User { get; set; } = null!;

        public byte[]? Secret { get; set; }

        // The 30-second step of the last accepted code. Only later codes are accepted, so none works twice.
        public long LastUsedStep { get; set; }

        // A new app that has not been confirmed yet. The current one keeps working until then.
        public byte[]? PendingSecret { get; set; }
        public DateTime? PendingExpiresAt { get; set; }
        public int PendingAttempts { get; set; }

        public int FailedAttempts { get; set; }
        public DateTime? LastAttemptAt { get; set; }

        // Changes with every setup, replacement or new set of recovery codes, so simultaneous ones cannot both succeed.
        public int Version { get; set; }
    }
}
