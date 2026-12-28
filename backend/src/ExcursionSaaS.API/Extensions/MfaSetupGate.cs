using ExcursionSaaS.Application.Interfaces.Security;

namespace ExcursionSaaS.API.Extensions;

/// <summary>
/// Lets an administrator or owner without MFA use this endpoint. Add it only to what the setup, signing in or out, or
/// deleting the account needs, and to the list in MfaSetupGateTests.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowWithoutRequiredMfaAttribute : Attribute;

/// <summary>
/// Refuses every other endpoint, also a public one, to someone who must set up MFA first. Who that is comes from the
/// database with each request: see MfaPolicy and SessionValidator.
/// </summary>
public static class MfaSetupGate
{
    /// <summary>Tells the frontend to open the setup. Other refusals have only a message.</summary>
    public const string Code = "MfaSetupRequired";
    private const string Message = "Your role requires two-factor authentication. Set it up to continue.";

    public static IApplicationBuilder UseMfaSetupGate(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.GetEndpoint() is { } endpoint
            && endpoint.Metadata.GetMetadata<AllowWithoutRequiredMfaAttribute>() == null
            && MustSetUpMfa(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = Message, code = Code });
            return;
        }
        await next(context);
    });

    public static bool MustSetUpMfa(HttpContext context) => context.Features.Get<ValidSession>()?.MustSetUpMfa == true;
}
