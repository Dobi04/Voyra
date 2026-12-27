namespace ExcursionSaaS.Application.Interfaces.Repositories;

/// <summary>Remembers used Google tickets, so that none works twice.</summary>
public interface IGoogleTicketRepository
{
    /// <summary>Marks a ticket as used now. Returns false when it was used before, also by a simultaneous request.</summary>
    Task<bool> TryUseAsync(string id, DateTime expiresAt);

    /// <summary>
    /// Marks a ticket as used together with the other unsaved changes, so it stays valid when they fail. If it was
    /// used before, saving fails.
    /// </summary>
    void UseWithNextSave(string id, DateTime expiresAt);
}
