namespace ExcursionSaaS.Domain.Entities
{
    /// <summary>A single-use code for signing in without the authenticator app. Deleted when it is used.</summary>
    public class MfaRecoveryCode
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public User User { get; set; } = null!;
        public string CodeHash { get; set; } = string.Empty;
    }
}
