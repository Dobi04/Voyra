using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExcursionSaaS.Application.Services;

/// <summary>Who or what caused an event. The name is written only to the columns that are cleared when the account is deleted.</summary>
public sealed record AuditActor(int? UserId, string Username, string? IpAddress)
{
    public static readonly AuditActor System = new(null, string.Empty, null);

    public static AuditActor From(User user, ICurrentUserService current) => new(user.Id, user.Username, current.IpAddress);

    /// <param name="details">Only identifiers and dates, never names or addresses of people.</param>
    public AuditLog Entry(string entityName, int entityId, AuditAction action, DateTime now, object? details = null)
    {
        var values = JsonSerializer.SerializeToNode(details ?? new { })!.AsObject();
        values["CausedBy"] = JsonValue.Create(UserId == null ? "System" : "User");
        return new AuditLog
        {
            EntityName = entityName,
            EntityId = entityId.ToString(),
            Action = action,
            UserId = UserId,
            Username = Username,
            IpAddress = IpAddress,
            Timestamp = now,
            NewValues = values.ToJsonString()
        };
    }
}
