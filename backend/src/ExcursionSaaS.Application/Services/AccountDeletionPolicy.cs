using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Services;

/// <summary>The only place with the periods of a deleted account. Changing one does not affect accounts that are already deleted.</summary>
public static class AccountDeletionPolicy
{
    public static readonly TimeSpan RestorePeriod = TimeSpan.FromDays(30);

    /// <summary>How long a candidate can answer.</summary>
    public static readonly TimeSpan OfferPeriod = TimeSpan.FromDays(7);

    /// <summary>With less time before the deletion, nobody gets an offer anymore.</summary>
    public static readonly TimeSpan MinOfferPeriod = TimeSpan.FromDays(3);

    public static readonly TimeSpan ReminderBeforeExpiry = TimeSpan.FromDays(1);

    public const int AuditLogMonths = 12;

    /// <summary>Every deletion sends emails to all members of the user's organisations.</summary>
    public const int MaxDeletionsPerHour = 3;

    /// <summary>
    /// The account can no longer be restored. Until the job deletes it, it must look like an account that does not exist.
    /// </summary>
    public static bool IsPastDue(User user, DateTime now) => user.DeletionDueAt <= now;
}
