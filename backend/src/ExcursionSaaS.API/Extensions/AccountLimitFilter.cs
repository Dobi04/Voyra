using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace ExcursionSaaS.API.Extensions;

/// <summary>
/// Limits requests per account and hour. The rate-limiting middleware cannot do this: it runs before authentication,
/// so that the limit per IP address is checked before any database query, and does not know the user yet.
/// As a resource filter, this runs after authorization but before the body is read, so failed requests count too.
/// Register each one as a singleton, because it holds the counters.
/// </summary>
public abstract class AccountLimitFilter(int requestsPerHour, string message) : IResourceFilter, IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(userId =>
        RateLimitPartition.GetFixedWindowLimiter(userId, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = requestsPerHour,
            Window = TimeSpan.FromHours(1),
            QueueLimit = 0
        }));

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var userId = context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("A limit per account requires a signed-in user.");

        using var lease = _limiter.AttemptAcquire(userId);
        if (!lease.IsAcquired)
            context.Result = new ObjectResult(new { message }) { StatusCode = StatusCodes.Status429TooManyRequests };
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }

    public void Dispose()
    {
        _limiter.Dispose();
        GC.SuppressFinalize(this);
    }
}

public sealed class LogoUploadLimitFilter() : AccountLimitFilter(UploadsPerHour,
    $"You can upload up to {UploadsPerHour} logos per hour. Please try again later.")
{
    public const int UploadsPerHour = 10;
}

/// <summary>Every change sends an email to the member, so an owner must not be able to send many.</summary>
public sealed class RoleChangeLimitFilter() : AccountLimitFilter(ChangesPerHour,
    $"You can change up to {ChangesPerHour} roles per hour. Please try again later.")
{
    public const int ChangesPerHour = 30;
}
