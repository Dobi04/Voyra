namespace ExcursionSaaS.Application.Services;

internal static class UtcTime
{
    /// <summary>The database does not store the kind, and without it browsers would read the value as local time.</summary>
    public static DateTime AsUtc(this DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public static DateTime Now(this TimeProvider time) => time.GetUtcNow().UtcDateTime;
}
