using ExcursionSaaS.Application;
using ExcursionSaaS.Application.Interfaces.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ExcursionSaaS.API.Controllers
{
    [ApiController]
    [Authorize(Roles = "Admin")]
    [EnableRateLimiting("api")]
    [Route("api/[controller]")]
    public class AdminController : ControllerBase
    {
        #region Constructor
        private readonly IAdminService _adminService;

        public AdminController(IAdminService adminService)
        {
            _adminService = adminService;
        }
        #endregion

        #region Endpoints
        [HttpGet("accounts-without-mfa")]
        public async Task<IActionResult> GetAccountsWithoutMfa(int page = 1, int pageSize = PaginationConstants.DefaultPageSize)
        {
            return Ok(await _adminService.GetAccountsWithoutMfaAsync(page, pageSize));
        }
        #endregion
    }
}
