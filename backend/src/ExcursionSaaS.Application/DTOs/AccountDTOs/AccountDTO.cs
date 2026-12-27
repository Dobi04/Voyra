namespace ExcursionSaaS.Application.DTOs.AccountDTOs
{
    public class AccountDTO
    {
        public string Name { get; set; } = string.Empty;
        public string Surname { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public bool HasPassword { get; set; }
        /// <summary>Empty when no Google account is connected.</summary>
        public DateTime? GoogleConnectedAt { get; set; }
    }
}
