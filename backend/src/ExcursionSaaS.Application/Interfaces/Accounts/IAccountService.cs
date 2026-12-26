using ExcursionSaaS.Application.DTOs.AccountDTOs;

namespace ExcursionSaaS.Application.Interfaces.Accounts
{
    public interface IAccountService
    {
        Task<AccountDTO> GetAccountAsync(int userId);
        Task<AccountDTO> UpdateAccountAsync(int userId, UpdateAccountDTO dto);
    }
}
