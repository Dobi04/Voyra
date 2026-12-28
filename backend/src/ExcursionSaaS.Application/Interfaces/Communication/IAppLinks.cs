namespace ExcursionSaaS.Application.Interfaces.Communication;

/// <summary>Addresses of the application for emails.</summary>
public interface IAppLinks
{
    /// <summary>Null when the public address is not configured. The email then has no button.</summary>
    string? To(string path);
}
