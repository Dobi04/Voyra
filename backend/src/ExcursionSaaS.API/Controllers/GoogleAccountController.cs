using ExcursionSaaS.API.Extensions;
using ExcursionSaaS.Application.DTOs.GoogleDTOs;
using ExcursionSaaS.Application.DTOs.MfaDTOs;
using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Enums.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace ExcursionSaaS.API.Controllers
{
    /// <summary>
    /// Google on the signed-in user's own account. A wrong password or code returns 400, not 401, because the
    /// frontend signs the user out after a 401.
    /// </summary>
    [ApiController]
    [Authorize]
    [EnableRateLimiting("auth")]
    [Route("api/Account/google")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class GoogleAccountController : ControllerBase
    {
        #region Constructor
        private readonly IGoogleAccountService _googleService;
        private readonly IConfiguration _configuration;

        public GoogleAccountController(IGoogleAccountService googleService, IConfiguration configuration)
        {
            _googleService = googleService;
            _configuration = configuration;
        }
        #endregion

        #region Endpoints
        [HttpPost("connect/start")]
        public Task<IActionResult> StartConnect() => RunAsync(async userId => OpenGoogle(await _googleService.StartConnectAsync(userId)));

        [HttpPost("connect/email-code")]
        public Task<IActionResult> SendConnectCode() => RunAsync(async userId => await _googleService.SendCodeAsync(userId, IdentityAction.GoogleConnect));

        /// <summary>Finishes connecting, after the return from Google.</summary>
        [HttpPost("connect")]
        public Task<IActionResult> Connect(MfaConfirmationDTO dto) => RunAsync(async userId =>
        {
            var token = await _googleService.ConnectAsync(userId, Request.Cookies[AuthCookies.GoogleStep], ReadConfirmation(dto));
            AuthCookies.ClearGoogleStep(Response);
            AuthCookies.SetSession(Response, _configuration, token);
            return new { message = "Google is connected." };
        });

        [HttpPost("disconnect/email-code")]
        public Task<IActionResult> SendDisconnectCode() => RunAsync(async userId => await _googleService.SendCodeAsync(userId, IdentityAction.GoogleDisconnect));

        [HttpPost("disconnect")]
        public Task<IActionResult> Disconnect(MfaConfirmationDTO dto) => RunAsync(async userId =>
        {
            AuthCookies.SetSession(Response, _configuration, await _googleService.DisconnectAsync(userId, ReadConfirmation(dto)));
            return new { message = "Google is disconnected." };
        });

        /// <summary>For accounts without a password: a new Google sign-in that confirms one action.</summary>
        [HttpPost("confirm")]
        [AllowWithoutRequiredMfa]
        public Task<IActionResult> StartConfirmation(GoogleConfirmationDTO dto) =>
            RunAsync(async userId => OpenGoogle(await _googleService.StartConfirmationAsync(userId, dto.Action!.Value)));
        #endregion

        #region Helpers
        private object OpenGoogle(GoogleStart start)
        {
            AuthCookies.SetGoogleFlow(Response, start.Flow);
            return new { url = start.Url };
        }

        private IdentityConfirmation ReadConfirmation(MfaConfirmationDTO dto) =>
            new(dto.Password, dto.Code, Request.Cookies[AuthCookies.GoogleProof]);

        private async Task<IActionResult> RunAsync(Func<int, Task<object>> action)
        {
            try
            {
                return Ok(await action(int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!)));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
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
