using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using System.Text.Json;

namespace ExcursionSaaS.Application.Services;

internal static class AccountAudit
{
    /// <param name="details">Never tokens, codes or Google identifiers.</param>
    public static AuditLog Entry(User user, AuditAction action, string? ipAddress, object? details = null) => new()
    {
        EntityName = nameof(User),
        EntityId = user.Id.ToString(),
        Action = action,
        UserId = user.Id,
        Username = user.Username,
        IpAddress = ipAddress,
        Timestamp = DateTime.UtcNow,
        NewValues = details == null ? null : JsonSerializer.Serialize(details)
    };
}
