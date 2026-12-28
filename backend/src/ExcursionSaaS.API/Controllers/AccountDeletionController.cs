using ExcursionSaaS.API.Extensions;
using ExcursionSaaS.Application.DTOs.AccountDTOs;
using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.Application.Interfaces.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace ExcursionSaaS.API.Controllers
{
    /// <summary>
    /// Deleting the signed-in user's own account. A wrong password or code returns 400, not 401, because the frontend
    /// signs the user out after a 401. 409 means that the page is out of date and must be loaded again.
    /// </summary>
    [ApiController]
    [Authorize]
    [EnableRateLimiting("auth")]
    [Route("api/Account/deletion")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class AccountDeletionController : ControllerBase
    {
        #region Constructor
        private readonly IAccountDeletionService _deletionService;

        public AccountDeletionController(IAccountDeletionService deletionService)
        {
            _deletionService = deletionService;
        }
        #endregion

        #region Endpoints
        /// <summary>What will happen, before the user confirms anything.</summary>
        [HttpGet]
        [AllowWithoutRequiredMfa]
        [EnableRateLimiting("api")]
        public Task<IActionResult> GetPreview() => RunAsync(userId => _deletionService.GetPreviewAsync(userId));

        [HttpPost("email-code")]
        [AllowWithoutRequiredMfa]
        public Task<IActionResult> SendCode() => RunAsync(userId => _deletionService.SendCodeAsync(userId));

        [HttpPost]
        [AllowWithoutRequiredMfa]
        public Task<IActionResult> Delete(DeleteAccountDTO dto) => RunAsync(async userId =>
        {
            var result = await _deletionService.DeleteAsync(userId, dto, Request.Cookies[AuthCookies.GoogleProof]);
            AuthCookies.Clear(Response);
            return result;
        });
        #endregion

        #region Helpers
        private async Task<IActionResult> RunAsync<T>(Func<int, Task<T>> action)
        {
            try
            {
                return Ok(await action(int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!)));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (AccountDeletionConflictException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (TooManyAttemptsException ex)
            {
                return StatusCode(StatusCodes.Status429TooManyRequests, new { message = ex.Message });
            }
        }
        #endregion
    }
}
