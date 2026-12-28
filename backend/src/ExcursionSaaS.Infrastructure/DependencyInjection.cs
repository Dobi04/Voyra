using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Application.Interfaces.Storage;
using ExcursionSaaS.Infrastructure.Communication;
using ExcursionSaaS.Infrastructure.EmailVerification;
using ExcursionSaaS.Infrastructure.Maintenance;
using ExcursionSaaS.Infrastructure.Persistence;
using ExcursionSaaS.Infrastructure.Persistence.Configurations.Repositories;
using ExcursionSaaS.Infrastructure.Security;
using ExcursionSaaS.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ExcursionSaaS.Infrastructure
{
    public static class DependencyInjection
    {
        #region Infrastructure Registration
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("DefaultConnection is not configured.");

            services.AddDbContext<AppDbContext>((serviceProvider, options) =>
            {
                options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 0)));
                options.AddInterceptors(serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>());
            });
            
            services.AddScoped<AuditSaveChangesInterceptor>();

            services.AddScoped<IPasswordHasher, PasswordHasher>();
            services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IUserCodeRepository, UserCodeRepository>();
            services.AddScoped<IUserMfaRepository, UserMfaRepository>();
            services.AddSingleton<ISecretProtector, SecretProtector>();
            services.AddSingleton<ITotpService, TotpService>();
            services.AddSingleton<IMfaTokenService, MfaTokenService>();
            services.AddSingleton<ITicketProtector, TicketProtector>();
            services.AddSingleton(_ => new GoogleBackchannel(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }));
            services.AddSingleton<IGoogleIdentityProvider, GoogleIdentityProvider>();
            services.AddScoped<IGoogleTicketRepository, GoogleTicketRepository>();
            services.AddScoped<IPasswordAttemptRepository, PasswordAttemptRepository>();
            services.AddScoped<IEmailSender, SmtpEmailSender>();
            services.AddSingleton<EmailQueue>();
            services.AddSingleton<IEmailQueue>(provider => provider.GetRequiredService<EmailQueue>());
            services.AddHostedService(provider => provider.GetRequiredService<EmailQueue>());

            services.AddSingleton<IAppLinks, AppLinks>();

            services.AddScoped<IOrganisationRepository, OrganisationRepository>();
            services.AddScoped<IOwnershipRepository, OwnershipRepository>();
            services.AddSingleton<AccountMaintenanceJob>();
            services.AddHostedService(provider => provider.GetRequiredService<AccountMaintenanceJob>());


            services.AddScoped<INotificationRepository, NotificationRepository>();

            services.AddScoped<IAuditLogRepository, AuditLogRepository>();

            services.AddScoped<ILogoStorage, LocalLogoStorage>();

            services.AddScoped<DevelopmentDataSeeder>();

            return services;
        }
        #endregion
    }
}
