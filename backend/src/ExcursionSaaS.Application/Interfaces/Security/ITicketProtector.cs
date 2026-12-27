namespace ExcursionSaaS.Application.Interfaces.Security;

/// <summary>Short-lived data that travels in a cookie.</summary>
public interface ITicket
{
    /// <summary>Selects the encryption key, so a ticket of one kind can never be read as another.</summary>
    static abstract string Purpose { get; }

    /// <summary>Identifies the ticket, so that it can be used only once.</summary>
    string Id { get; }

    DateTime ExpiresAt { get; }
}

/// <summary>Encrypts tickets, so the browser can neither read nor change them.</summary>
public interface ITicketProtector
{
    string Protect<T>(T ticket) where T : class, ITicket;

    /// <summary>Returns null when the ticket is missing, changed, expired or of another kind.</summary>
    T? Unprotect<T>(string? value) where T : class, ITicket;
}
