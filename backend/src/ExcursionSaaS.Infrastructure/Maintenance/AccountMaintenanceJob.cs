using ExcursionSaaS.Application.Interfaces.Accounts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ExcursionSaaS.Infrastructure.Maintenance
{
    /// <summary>
    /// Ends offers, sends reminders, deletes accounts whose time is up, and removes old audit entries. Every item has its own
    /// transaction and is checked again after locking, so it is safe to repeat, to interrupt and to run in several instances.
    /// </summary>
    public class AccountMaintenanceJob : BackgroundService
    {
        #region Constants and Constructor
        public const string EnabledSetting = "AccountMaintenance:Enabled";
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly bool _isEnabled;
        private readonly ILogger<AccountMaintenanceJob> _logger;

        public AccountMaintenanceJob(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<AccountMaintenanceJob> logger)
        {
            _scopeFactory = scopeFactory;
            _isEnabled = ReadIsEnabled(configuration[EnabledSetting]);
            _logger = logger;
        }

        /// <summary>A value that cannot be read stops the API: the job deletes data, so it must not run when someone tried to turn it off.</summary>
        public static bool ReadIsEnabled(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return true;
            return bool.TryParse(value, out var isEnabled)
                ? isEnabled
                : throw new InvalidOperationException($"{EnabledSetting} must be true or false.");
        }
        #endregion

        #region Schedule
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_isEnabled)
            {
                _logger.LogWarning("Account maintenance is off. Deleted accounts and old audit entries will not be removed, and no reminders are sent.");
                return;
            }

            using var timer = new PeriodicTimer(Interval);
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        #endregion

        #region Work
        public async Task RunOnceAsync(CancellationToken stoppingToken = default)
        {
            // Offers first, so an organisation can still get a candidate before anything is deleted.
            await ForEachAsync("process organisation", s => s.FindOrganisationsAsync(), (s, id) => s.ProcessOrganisationAsync(id), stoppingToken);
            await ForEachAsync("send the reminder for offer", s => s.FindRemindersAsync(), (s, id) => s.SendReminderAsync(id), stoppingToken);
            await ForEachAsync("send the MFA reminder to account", s => s.FindMfaRemindersAsync(), (s, id) => s.SendMfaReminderAsync(id), stoppingToken);
            await ForEachAsync("permanently delete account", s => s.FindDueAccountsAsync(), async (s, id) =>
            {
                if (await s.DeletePermanentlyAsync(id))
                    _logger.LogInformation("Account {Id} was deleted permanently.", id);
            }, stoppingToken);
            await TryAsync("delete old audit entries", null, async s =>
            {
                if (await s.DeleteOldAuditLogsAsync(stoppingToken) is > 0 and var count)
                    _logger.LogInformation("{Count} old audit entries were deleted.", count);
            }, stoppingToken);
        }

        private async Task ForEachAsync(string task, Func<IAccountMaintenanceService, Task<List<int>>> find,
            Func<IAccountMaintenanceService, int, Task> process, CancellationToken stoppingToken)
        {
            List<int> ids = [];
            await TryAsync($"find what to do: {task}", null, async s => ids = await find(s), stoppingToken);
            foreach (var id in ids)
                await TryAsync(task, id, s => process(s, id), stoppingToken);
        }

        /// <summary>A failed item stays for the next run and does not stop the others. Only identifiers are logged, no personal data.</summary>
        private async Task TryAsync(string task, int? id, Func<IAccountMaintenanceService, Task> action, CancellationToken stoppingToken)
        {
            if (stoppingToken.IsCancellationRequested)
                return;
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                await action(scope.ServiceProvider.GetRequiredService<IAccountMaintenanceService>());
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(exception, "Account maintenance could not {Task} {Id}. It will be tried again.", task, id);
            }
        }
        #endregion
    }
}
