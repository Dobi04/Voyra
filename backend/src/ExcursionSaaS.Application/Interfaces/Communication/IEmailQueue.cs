namespace ExcursionSaaS.Application.Interfaces.Communication;

public sealed record QueuedEmail(string To, string Subject, string HtmlBody);

/// <summary>
/// Sends emails after the response. Use it when waiting for the mail server would reveal
/// that an account exists. Queued emails are lost if the application stops.
/// </summary>
public interface IEmailQueue
{
    void Enqueue(QueuedEmail email);
}
