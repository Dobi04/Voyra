using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.DTOs.MfaDTOs;
using ExcursionSaaS.Application.Exceptions;
using ExcursionSaaS.API.Extensions;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace ExcursionSaaS.API.Controllers
{
    [ApiController]
    [EnableRateLimiting("auth")]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        #region Constants and Constructors
        private readonly IAuthServices _authService;
        private readonly IPasswordResetService _passwordResetService;
        private readonly IConfiguration _configuration;

        public AuthController(IAuthServices authService, IPasswordResetService passwordResetService, IConfiguration configuration)
        {
            _authService = authService;
            _passwordResetService = passwordResetService;
            _configuration = configuration;
        }
        #endregion

        #region Authentication Endpoints
        [HttpGet("me")]
        [AllowWithoutRequiredMfa]
        [AllowAnonymous]
        [DisableRateLimiting]
        public IActionResult Me()
        {
            var username = User.FindFirstValue(ClaimTypes.Name);
            var role = User.FindFirstValue(ClaimTypes.Role);

            // The frontend opens the setup when it is required. MfaSetupGate enforces it.
            return Ok(new { username, role, mfaSetupRequired = MfaSetupGate.MustSetUpMfa(HttpContext) });
        }

        [HttpPost("register")]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> Register(RegistrationDTO dto)
        {
            try
            {
                var result = await _authService.RegisterAsync(dto);
                return Ok(result);

            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (DbUpdateException ex) when (GlobalExceptionHandler.IsUniqueConstraintViolation(ex))
            {
                return Ok(new MessageResponseDTO
                {
                    Message = "Registration successful. Please check your email for the verification code."
                });
            }
        }

        [HttpPost("login")]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> Login(LogInDTO dto)
        {
            try
            {
                var result = await _authService.LoginAsync(dto);
                if (result.MfaRequired)
                {
                    AuthCookies.SetMfa(Response, result.MfaToken);
                    return Ok(result);
                }
                if (result.RestoreRequired)
                {
                    AuthCookies.SetRestore(Response, result.RestoreToken);
                    return Ok(result);
                }

                AuthCookies.SetSession(Response, _configuration, result.Token);
                result.Token = string.Empty;
                return Ok(result);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Unauthorized(new { message = ex.Message });
            }
        }

        /// <summary>The second step: a code from the authenticator app or a recovery code.</summary>
        [HttpPost("login/mfa")]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> LoginWithMfa(MfaCodeDTO dto)
        {
            try
            {
                var result = await _authService.LoginWithMfaAsync(Request.Cookies[AuthCookies.Mfa], dto.Code);
                AuthCookies.ClearMfa(Response);
                AuthCookies.ClearGoogleStep(Response);
                if (result.RestoreRequired)
                {
                    AuthCookies.SetRestore(Response, result.RestoreToken);
                    return Ok(result);
                }
                AuthCookies.SetSession(Response, _configuration, result.Token);
                result.Token = string.Empty;
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (UnauthorizedAccessException ex)
            {
                AuthCookies.ClearMfa(Response);
                return Unauthorized(new { message = ex.Message });
            }
            catch (TooManyAttemptsException ex)
            {
                return StatusCode(StatusCodes.Status429TooManyRequests, new { message = ex.Message });
            }
        }

        [HttpPost("logout")]
        [AllowWithoutRequiredMfa]
        [DisableRateLimiting]
        public IActionResult Logout()
        {
            AuthCookies.Clear(Response);
            return Ok(new { message = "Logged out successfully." });
        }

        [HttpPost("verify-email")]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> VerifyEmail(VerifyEmailDto dto)
        {
            try
            {
                var result = await _authService.VerifyEmailAsync(dto);
                AuthCookies.SetSession(Response, _configuration, result.Token);
                result.Token = string.Empty;
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                {
                    return BadRequest(new { message = ex.Message });
                }
            }
            catch (DbUpdateException ex) when (GlobalExceptionHandler.IsUniqueConstraintViolation(ex))
            {
                return BadRequest(new { message = "Registration could not be completed. Please register again." });
            }
        }

        [HttpPost("resend-code")]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> ResendCode(ResendVerificationCodeDTO dto)
        {
            try
            {
                var result = await _authService.ResendVerificationCodeAsync(dto);
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                {
                    return BadRequest(new { message = ex.Message });
                }
            }
        }
        #endregion

        #region Password Reset Endpoints
        [HttpPost("forgot-password")]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordDTO dto)
        {
            try
            {
                return Ok(await _passwordResetService.RequestAsync(dto));
            }
            catch (DbUpdateException ex) when (GlobalExceptionHandler.IsUniqueConstraintViolation(ex))
            {
                // Two simultaneous first requests. An error would reveal that the account exists.
                return Ok(new MessageResponseDTO { Message = PasswordResetService.RequestedMessage });
            }
        }

        [HttpPost("reset-password")]
        [AllowWithoutRequiredMfa]
        public async Task<IActionResult> ResetPassword(ResetPasswordDTO dto)
        {
            try
            {
                var result = await _passwordResetService.ResetAsync(dto);
                AuthCookies.Clear(Response);
                return Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }
        #endregion
    }
}
