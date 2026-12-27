using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Domain.Entities
{
    public class User
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Surname { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        // Empty for an account that was created with Google and has no password yet.
        public string? PasswordHash { get; set; }
        // Google's permanent identifier of the connected account (the sub claim). The email address can change.
        public string? GoogleSubject { get; set; }
        public DateTime? GoogleConnectedAt { get; set; }
        public Roles Role { get; set; } = Roles.User;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        // Increased to revoke every session of the user.
        public int SessionVersion { get; set; }
        // When MFA was turned on. Empty while it is off or its setup is not finished.
        public DateTime? MfaEnabledAt { get; set; }
        public bool isEmailVerified { get; set; } = false;
    }
}
