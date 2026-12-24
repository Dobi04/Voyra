using ExcursionSaaS.Application.Interfaces.Communication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Threading.Channels;

namespace ExcursionSaaS.Infrastructure.Communication
{
    public class EmailQueue : BackgroundService, IEmailQueue
    {
        #region Constants and Constructor
        private const int Capacity = 1000;
        private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(60);

        private readonly Channel<QueuedEmail> _channel = Channel.CreateBounded<QueuedEmail>(Capacity);
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<EmailQueue> _logger;

        public EmailQueue(IServiceScopeFactory scopeFactory, ILogger<EmailQueue> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }
        #endregion

        #region Queue
        public void Enqueue(QueuedEmail email)
        {
            if (!_channel.Writer.TryWrite(email))
                _logger.LogError("The email queue is full. An email was not sent: {Subject}", email.Subject);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await foreach (var email in _channel.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<IEmailSender>()
                        .SendEmailAsync(email.To, email.Subject, email.HtmlBody)
                        .WaitAsync(SendTimeout, stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    // One failed email must not stop the queue. The recipient and content are not logged.
                    _logger.LogError(exception, "Sending an email failed: {Subject}", email.Subject);
                }
            }
        }
        #endregion
    }
}
