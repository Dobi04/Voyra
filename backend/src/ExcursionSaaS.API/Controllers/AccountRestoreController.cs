using ExcursionSaaS.API.Extensions;
using ExcursionSaaS.Application.Interfaces.Accounts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ExcursionSaaS.API.Controllers
{
    /// <summary>Restoring a deleted account. Only the cookie from a correct login opens it, and a session does not.</summary>
    [ApiController]
    [EnableRateLimiting("auth")]
    [Route("api/Auth/restore")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class AccountRestoreController : ControllerBase
    {
        #region Constructor
        private readonly IAccountRestoreService _restoreService;
        private readonly IConfiguration _configuration;

        public AccountRestoreController(IAccountRestoreService restoreService, IConfiguration configuration)
        {
            _restoreService = restoreService;
            _configuration = configuration;
        }
        #endregion

        #region Endpoints
        [HttpGet]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> Get()
        {
            try
            {
                return Ok(await _restoreService.GetAsync(Request.Cookies[AuthCookies.Restore]));
            }
            catch (UnauthorizedAccessException ex)
            {
                AuthCookies.ClearRestore(Response);
                return Unauthorized(new { message = ex.Message });
            }
        }

        /// <summary>Restores the account and signs the user in.</summary>
        [HttpPost]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> Restore()
        {
            try
            {
                var result = await _restoreService.RestoreAsync(Request.Cookies[AuthCookies.Restore]);
                AuthCookies.Clear(Response);
                AuthCookies.SetSession(Response, _configuration, result.Token);
                result.Token = string.Empty;
                return Ok(result);
            }
            catch (UnauthorizedAccessException ex)
            {
                AuthCookies.ClearRestore(Response);
                return Unauthorized(new { message = ex.Message });
            }
        }
        #endregion
    }
}
