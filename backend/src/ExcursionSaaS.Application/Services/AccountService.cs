using ExcursionSaaS.Application.DTOs.AccountDTOs;
using ExcursionSaaS.Application.Interfaces.Accounts;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Services
{
    public class AccountService : IAccountService
    {
        #region Constructor
        private readonly IUserRepository _userRepository;

        public AccountService(IUserRepository userRepository)
        {
            _userRepository = userRepository;
        }
        #endregion

        #region Public Methods
        public async Task<AccountDTO> GetAccountAsync(int userId) => ToDTO(await FindUserAsync(userId));

        public async Task<AccountDTO> UpdateAccountAsync(int userId, UpdateAccountDTO dto)
        {
            var user = await FindUserAsync(userId);

            user.Name = dto.Name.Trim();
            user.Surname = dto.Surname.Trim();
            await _userRepository.SaveChangesAsync();

            return ToDTO(user);
        }
        #endregion

        #region Helper Methods
        // A valid token can outlive its account, so a missing user means that the session is no longer valid.
        private async Task<User> FindUserAsync(int userId) =>
            await _userRepository.FindByIdAsync(userId)
                ?? throw new UnauthorizedAccessException("This account no longer exists.");

        private static AccountDTO ToDTO(User user) => new()
        {
            Name = user.Name,
            Surname = user.Surname,
            Username = user.Username,
            Email = user.Email,
            Role = user.Role.ToString(),
            CreatedAt = user.CreatedAt,
            HasPassword = user.PasswordHash != null,
            // The database does not store the kind, and without it browsers would read the value as local time.
            GoogleConnectedAt = user.GoogleConnectedAt is { } connectedAt ? DateTime.SpecifyKind(connectedAt, DateTimeKind.Utc) : null
        };
        #endregion
    }
}
