using ExcursionSaaS.Domain.Entities;
using System.Linq.Expressions;

namespace ExcursionSaaS.Application.Services;

/// <summary>
/// The only place that decides whether an organisation is suspended. For now that is while its owner's account is
/// deleted and nobody has taken over. A suspended organisation is read-only and only its members see it.
/// </summary>
public static class OrganisationSuspension
{
    public const string Message = "This organisation is suspended until it gets a new owner. Nothing can be changed until then.";

    /// <summary>For queries.</summary>
    public static readonly Expression<Func<Organisation, bool>> IsNotSuspended = organisation => organisation.Owner.DeactivatedAt == null;

    /// <summary>The owner must be loaded.</summary>
    public static bool IsSuspended(Organisation organisation) => organisation.Owner.DeactivatedAt != null;

    public static DateTime? GetEnd(Organisation organisation) => organisation.Owner.DeletionDueAt;
}
