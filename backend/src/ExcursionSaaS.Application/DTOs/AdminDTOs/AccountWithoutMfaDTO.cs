namespace ExcursionSaaS.Application.DTOs.AdminDTOs
{
    /// <summary>An account whose role requires MFA, but which has not turned it on.</summary>
    public class AccountWithoutMfaDTO
    {
        public int Id { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Surname { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
    }
}
