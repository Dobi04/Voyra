using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Text.Json;

namespace ExcursionSaaS.Infrastructure.Persistence
{
    public class AuditSaveChangesInterceptor : SaveChangesInterceptor
    {
        #region Configuration and Constructor
        private static readonly HashSet<string> AuditedEntityNames = new(StringComparer.Ordinal)
        {
            nameof(Organisation),
            nameof(OrganisationMember),
            nameof(Event),
            nameof(User)
            // Add or remove entities as needed.
        };

        // Replaced with *** in every audited entity. Add each new secret column, also in entities that are not audited yet.
        private static readonly HashSet<string> SecretColumns = new(StringComparer.OrdinalIgnoreCase)
        {
            nameof(User.PasswordHash),
            nameof(User.GoogleSubject),
            nameof(UserCode.CodeHash),
            nameof(PendingUserRegistration.VerificationCode),
            nameof(UserMfa.Secret),
            nameof(UserMfa.PendingSecret)
        };

        // Also replaced when a user is deleted. The entry would otherwise keep what the deletion should remove.
        private static readonly HashSet<string> PersonalColumns = new(StringComparer.Ordinal)
        {
            nameof(User.Name),
            nameof(User.Surname),
            nameof(User.Username),
            nameof(User.Email)
        };

        private readonly ICurrentUserService _currentUserService;
        private List<PendingAuditEntry>? _pendingEntries;

        public AuditSaveChangesInterceptor(ICurrentUserService currentUserService)
        {
            _currentUserService = currentUserService;
        }
        #endregion

        #region Save Lifecycle
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is AppDbContext dbContext)
            {
                _pendingEntries = dbContext.ChangeTracker.Entries()
                    .Where(entry => entry.Entity is not AuditLog &&
                        AuditedEntityNames.Contains(entry.Metadata.ClrType.Name) &&
                        entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                    .Select(CreatePendingEntry)
                    .ToList();
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        public override async ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (_pendingEntries is { Count: > 0 } pending && eventData.Context is AppDbContext dbContext)
            {
                _pendingEntries = null;

                var auditLogs = pending.Select(pendingEntry => new AuditLog
                {
                    EntityName = pendingEntry.EntityName,
                    EntityId = pendingEntry.EntityId ?? GetEntityId(pendingEntry.Entry),
                    Action = pendingEntry.Action,
                    UserId = _currentUserService.UserId,
                    Username = _currentUserService.Username ?? string.Empty,
                    IpAddress = _currentUserService.IpAddress,
                    Timestamp = DateTime.UtcNow,
                    OldValues = pendingEntry.OldValues,
                    NewValues = pendingEntry.NewValues
                }).ToList();

                await dbContext.AuditLogs.AddRangeAsync(auditLogs, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            return await base.SavedChangesAsync(eventData, result, cancellationToken);
        }
        #endregion

        #region Audit Entry Helpers
        private static PendingAuditEntry CreatePendingEntry(EntityEntry entry)
        {
            var action = entry.State switch
            {
                EntityState.Added => AuditAction.Create,
                EntityState.Modified => AuditAction.Update,
                EntityState.Deleted => AuditAction.Delete,
                _ => throw new InvalidOperationException("Unsupported audit entry state.")
            };

            var entityId = entry.State == EntityState.Added ? null : GetEntityId(entry);

            return new PendingAuditEntry(
                Entry: entry,
                EntityName: entry.Metadata.ClrType.Name,
                Action: action,
                EntityId: entityId,
                OldValues: SerializeValues(entry, useOriginalValues: true),
                NewValues: SerializeValues(entry, useOriginalValues: false));
        }

        private static string GetEntityId(EntityEntry entry)
        {
            var key = entry.Properties.FirstOrDefault(property => property.Metadata.IsPrimaryKey());
            return key?.CurrentValue?.ToString() ?? string.Empty;
        }

        private static string? SerializeValues(EntityEntry entry, bool useOriginalValues)
        {
            var values = new Dictionary<string, object?>();

            foreach (var property in entry.Properties)
            {
                if (entry.State == EntityState.Modified && !property.IsModified)
                    continue;

                var value = useOriginalValues ? property.OriginalValue : property.CurrentValue;
                values[property.Metadata.Name] = IsHidden(entry, property.Metadata.Name) ? "***" : value;
            }

            return values.Count == 0 ? null : JsonSerializer.Serialize(values);
        }

        private static bool IsHidden(EntityEntry entry, string column) =>
            SecretColumns.Contains(column)
            || (entry is { Entity: User, State: EntityState.Deleted } && PersonalColumns.Contains(column));

        private sealed record PendingAuditEntry(
            EntityEntry Entry,
            string EntityName,
            AuditAction Action,
            string? EntityId,
            string? OldValues,
            string? NewValues);
        #endregion
    }
}