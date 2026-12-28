using ExcursionSaaS.API.Extensions;
using ExcursionSaaS.Application.DTOs.MfaDTOs;
using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace ExcursionSaaS.API.Controllers
{
    /// <summary>
    /// Two-factor authentication of the signed-in user. A wrong password or code returns 400, not 401,
    /// because the frontend signs the user out after a 401.
    /// </summary>
    [ApiController]
    [Authorize]
    [EnableRateLimiting("auth")]
    [Route("api/Account/mfa")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)] // Responses contain secrets.
    public class MfaController : ControllerBase
    {
        #region Constructor
        private readonly IMfaService _mfaService;
        private readonly IConfiguration _configuration;

        public MfaController(IMfaService mfaService, IConfiguration configuration)
        {
            _mfaService = mfaService;
            _configuration = configuration;
        }
        #endregion

        #region Endpoints
        [HttpGet]
        [AllowWithoutRequiredMfa]
        [EnableRateLimiting("api")]
        public Task<IActionResult> GetStatus() => RunAsync(userId => _mfaService.GetStatusAsync(userId));

        [HttpPost("setup/email-code")]
        [AllowWithoutRequiredMfa]
        public Task<IActionResult> SendSetupCode() => RunAsync(userId => _mfaService.SendSetupCodeAsync(userId));

        [HttpPost("setup")]
        [AllowWithoutRequiredMfa]
        public Task<IActionResult> StartSetup(MfaConfirmationDTO dto) => RunAsync(userId => _mfaService.StartSetupAsync(userId, ReadConfirmation(dto)));

        [HttpPost("replace")]
        public Task<IActionResult> StartReplacement(MfaConfirmationDTO dto) => RunAsync(userId => _mfaService.StartReplacementAsync(userId, ReadConfirmation(dto)));

        [HttpPost("confirm")]
        [AllowWithoutRequiredMfa]
        public Task<IActionResult> Confirm(MfaCodeDTO dto) => RunAsync(async userId =>
        {
            var result = await _mfaService.ConfirmAppAsync(userId, dto);
            AuthCookies.SetSession(Response, _configuration, result.Token);
            return result;
        });

        [HttpPost("recovery-codes")]
        public Task<IActionResult> CreateRecoveryCodes(MfaConfirmationDTO dto) => RunAsync(userId => _mfaService.CreateRecoveryCodesAsync(userId, ReadConfirmation(dto)));

        [HttpPost("disable")]
        public Task<IActionResult> Disable(MfaConfirmationDTO dto) => RunAsync(userId => _mfaService.DisableAsync(userId, ReadConfirmation(dto)));
        #endregion

        #region Helpers
        private IdentityConfirmation ReadConfirmation(MfaConfirmationDTO dto) =>
            new(dto.Password, dto.Code, Request.Cookies[AuthCookies.GoogleProof]);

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
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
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
