using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace ExcursionSaaS.API.Extensions;

/// <summary>
/// Limits logo uploads per account. The rate-limiting middleware cannot do this: it runs before authentication,
/// so that the limit per IP address is checked before any database query, and does not know the user yet.
/// As a resource filter, this runs after authorization but before the file is read, so failed uploads count too.
/// Register it as a singleton, because it holds the counters.
/// </summary>
public sealed class LogoUploadLimitFilter : IResourceFilter, IDisposable
{
    public const int UploadsPerHour = 10;

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(userId =>
        RateLimitPartition.GetFixedWindowLimiter(userId, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = UploadsPerHour,
            Window = TimeSpan.FromHours(1),
            QueueLimit = 0
        }));

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var userId = context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The logo upload limit requires a signed-in user.");

        using var lease = _limiter.AttemptAcquire(userId);
        if (!lease.IsAcquired)
            context.Result = new ObjectResult(new { message = $"You can upload up to {UploadsPerHour} logos per hour. Please try again later." })
            {
                StatusCode = StatusCodes.Status429TooManyRequests
            };
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }

    public void Dispose() => _limiter.Dispose();
}
