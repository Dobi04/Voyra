using ExcursionSaaS.Application.DTOs.AdminDTOs;
using ExcursionSaaS.Application.DTOs.Common;

namespace ExcursionSaaS.Application.Interfaces.Admin;

public interface IAdminService
{
    Task<PagedResponseDTO<AccountWithoutMfaDTO>> GetAccountsWithoutMfaAsync(int page, int pageSize);
}
