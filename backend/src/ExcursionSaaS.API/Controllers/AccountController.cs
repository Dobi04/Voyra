using ExcursionSaaS.Application.DTOs.AccountDTOs;
using ExcursionSaaS.Application.Interfaces.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace ExcursionSaaS.API.Controllers
{
    /// <summary>The signed-in user's own account. The user always comes from the session, never from the request.</summary>
    [ApiController]
    [Authorize]
    [EnableRateLimiting("api")]
    [Route("api/[controller]")]
    public class AccountController : ControllerBase
    {
        #region Constructor
        private readonly IAccountService _accountService;

        public AccountController(IAccountService accountService)
        {
            _accountService = accountService;
        }
        #endregion

        #region Endpoints
        [HttpGet]
        public async Task<IActionResult> GetAccount()
        {
            try
            {
                return Ok(await _accountService.GetAccountAsync(GetUserId()));
            }
            catch (UnauthorizedAccessException ex)
            {
                return Unauthorized(new { message = ex.Message });
            }
        }

        [HttpPut]
        public async Task<IActionResult> UpdateAccount(UpdateAccountDTO dto)
        {
            try
            {
                return Ok(await _accountService.UpdateAccountAsync(GetUserId(), dto));
            }
            catch (UnauthorizedAccessException ex)
            {
                return Unauthorized(new { message = ex.Message });
            }
        }
        #endregion

        #region Helper Methods
        private int GetUserId()
        {
            return int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new UnauthorizedAccessException("User ID claim not found."));
        }
        #endregion
    }
}
