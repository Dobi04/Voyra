using ExcursionSaaS.Application.DTOs.AdminDTOs;
using ExcursionSaaS.Application.DTOs.Common;
using ExcursionSaaS.Application.Interfaces.Admin;
using ExcursionSaaS.Application.Interfaces.Repositories;

namespace ExcursionSaaS.Application.Services;

public class AdminService : IAdminService
{
    private readonly IUserRepository _userRepository;

    public AdminService(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    public async Task<PagedResponseDTO<AccountWithoutMfaDTO>> GetAccountsWithoutMfaAsync(int page, int pageSize)
    {
        page = Math.Clamp(page, 1, PaginationConstants.MaxPage);
        pageSize = pageSize <= 0 ? PaginationConstants.DefaultPageSize : Math.Min(pageSize, PaginationConstants.MaxPageSize);

        var (items, totalCount) = await _userRepository.GetWithoutMfaAsync(MfaPolicy.ExemptRoles, page, pageSize);

        return new PagedResponseDTO<AccountWithoutMfaDTO>
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize)
        };
    }
}
