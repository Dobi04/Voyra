using ExcursionSaaS.API.Extensions;
using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.GoogleDTOs;
using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ExcursionSaaS.API.Controllers
{
    /// <summary>
    /// Signing in and registering with Google. The session cookie is Strict, so browsers do not send it with the return
    /// from Google. The callback therefore only creates cookies and opens a page of the frontend, which continues
    /// with ordinary requests.
    /// </summary>
    [ApiController]
    [EnableRateLimiting("auth")]
    [Route("api/Auth/google")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class GoogleAuthController : ControllerBase
    {
        #region Constants and Constructor
        // Relative, so it stays on the address that Google returned to. It contains no details of the result.
        private const string ReturnPage = "/auth/google";

        private readonly IGoogleSignInService _signInService;
        private readonly IGoogleIdentityProvider _google;
        private readonly IConfiguration _configuration;

        public GoogleAuthController(IGoogleSignInService signInService, IGoogleIdentityProvider google, IConfiguration configuration)
        {
            _signInService = signInService;
            _google = google;
            _configuration = configuration;
        }
        #endregion

        #region Endpoints
        /// <summary>Whether to show the Google buttons.</summary>
        [HttpGet]
        [AllowWithoutRequiredMfa]
        [EnableRateLimiting("api")]
        public IActionResult GetStatus() => Ok(new { isEnabled = _google.IsEnabled });

        /// <summary>Returns the Google page to open.</summary>
        [HttpPost("start")]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> Start(GoogleStartDTO dto)
        {
            try
            {
                var start = await _signInService.StartAsync(dto.ReturnPath);
                AuthCookies.SetGoogleFlow(Response, start.Flow);
                return Ok(new { url = start.Url });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("callback")]
        [AllowWithoutRequiredMfa]
        [EnableRateLimiting("api")] // A refused request would leave the user on an empty page.
        public async Task<IActionResult> Callback(string? state, string? code, string? error)
        {
            var result = await _signInService.CompleteAsync(Request.Cookies[AuthCookies.GoogleFlow], new GoogleCallback(state, code, error));

            AuthCookies.ClearGoogleFlow(Response);
            AuthCookies.SetGoogleStep(Response, result.Step);
            if (result.SessionToken != null)
                AuthCookies.SetSession(Response, _configuration, result.SessionToken);
            if (result.MfaToken != null)
                AuthCookies.SetMfa(Response, result.MfaToken);
            if (result.RestoreToken != null)
                AuthCookies.SetRestore(Response, result.RestoreToken);
            if (result.Proof != null)
                AuthCookies.SetGoogleProof(Response, result.Proof);

            // The address of this request contains the code.
            Response.Headers["Referrer-Policy"] = "no-referrer";
            return LocalRedirect(ReturnPage);
        }

        /// <summary>What the frontend shows after the return from Google.</summary>
        [HttpGet("result")]
        [AllowWithoutRequiredMfa]
        [EnableRateLimiting("api")]
        public async Task<IActionResult> GetResult() => Ok(await _signInService.GetResultAsync(Request.Cookies[AuthCookies.GoogleStep]));

        [HttpPost("register")]
        [AllowWithoutRequiredMfa]
        public Task<IActionResult> Register(GoogleRegistrationDTO dto) =>
            SignInAsync(() => _signInService.RegisterAsync(Request.Cookies[AuthCookies.GoogleStep], dto));

        /// <summary>Connects Google to the existing account with the same email. A wrong password returns 400.</summary>
        [HttpPost("link")]
        [AllowWithoutRequiredMfa]
        public Task<IActionResult> Link(GoogleLinkDTO dto) =>
            SignInAsync(() => _signInService.LinkAsync(Request.Cookies[AuthCookies.GoogleStep], dto));
        #endregion

        #region Helpers
        private async Task<IActionResult> SignInAsync(Func<Task<AuthResponseDTO>> action)
        {
            try
            {
                var result = await action();
                AuthCookies.ClearGoogleStep(Response);
                if (result.MfaRequired)
                    AuthCookies.SetMfa(Response, result.MfaToken);
                else if (result.RestoreRequired)
                    AuthCookies.SetRestore(Response, result.RestoreToken);
                else
                    AuthCookies.SetSession(Response, _configuration, result.Token);

                result.Token = string.Empty;
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (TooManyAttemptsException ex)
            {
                return StatusCode(StatusCodes.Status429TooManyRequests, new { message = ex.Message });
            }
        }
        #endregion
    }
}
