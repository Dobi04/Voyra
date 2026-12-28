using ExcursionSaaS.Application.Interfaces.Organisations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace ExcursionSaaS.API.Controllers
{
    /// <summary>Offers to take over an organisation. OrganisationController makes those of a manual transfer.</summary>
    [ApiController]
    [Authorize]
    [EnableRateLimiting("api")]
    [Route("api/Organisation/offers")]
    public class OwnershipOfferController : ControllerBase
    {
        #region Constructor
        private readonly IOwnershipOfferService _offerService;

        public OwnershipOfferController(IOwnershipOfferService offerService)
        {
            _offerService = offerService;
        }
        #endregion

        #region Endpoints
        [HttpGet]
        public async Task<IActionResult> GetMine() => Ok(await _offerService.GetMineAsync(GetUserId()));

        [HttpPost("{offerId:int}/accept")]
        public Task<IActionResult> Accept(int offerId) => RunAsync(() => _offerService.AcceptAsync(offerId, GetUserId()));

        [HttpPost("{offerId:int}/decline")]
        public Task<IActionResult> Decline(int offerId) => RunAsync(() => _offerService.DeclineAsync(offerId, GetUserId()));

        /// <summary>For the owner of the organisation, not for the person who has the offer.</summary>
        [HttpPost("{offerId:int}/withdraw")]
        public Task<IActionResult> Withdraw(int offerId) => RunAsync(() => _offerService.WithdrawAsync(offerId, GetUserId()));
        #endregion

        #region Helpers
        private int GetUserId() => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        private async Task<IActionResult> RunAsync(Func<Task> action)
        {
            try
            {
                await action();
                return NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }
        #endregion
    }
}
