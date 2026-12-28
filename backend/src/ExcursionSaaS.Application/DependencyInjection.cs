using ExcursionSaaS.Application.Interfaces.Accounts;
using ExcursionSaaS.Application.Interfaces.Admin;
using ExcursionSaaS.Application.Interfaces.AuditLogs;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Organisations;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ExcursionSaaS.Application
{
    public static class DependencyInjection
    {
        #region Service Registration
        public static IServiceCollection AddApplication(this IServiceCollection services)
        {
            services.AddScoped<IAuthServices, AuthService>();
            services.AddScoped<IAccountService, AccountService>();
            services.AddScoped<IPasswordResetService, PasswordResetService>();
            services.AddScoped<IUserCodeService, UserCodeService>();
            services.AddScoped<ISecondFactorVerifier, SecondFactorVerifier>();
            services.AddScoped<IMfaService, MfaService>();
            services.AddScoped<IFirstFactorVerifier, FirstFactorVerifier>();
            services.AddScoped<IIdentityConfirmationService, IdentityConfirmationService>();
            services.AddScoped<IGoogleSignInService, GoogleSignInService>();
            services.AddScoped<IGoogleAccountService, GoogleAccountService>();
            services.AddScoped<IGoogleLinker, GoogleLinker>();
            services.AddScoped<IAdminService, AdminService>();
            services.AddScoped<ISessionValidator, SessionValidator>();
            services.AddScoped<IOrganisationService, OrganisationService>();
            services.AddScoped<IOwnershipOfferService, OwnershipOfferService>();
            services.AddScoped<IOwnershipTransferProcess, OwnershipTransferProcess>();
            services.AddScoped<IAccountDeletionService, AccountDeletionService>();
            services.AddScoped<IAccountRestoreService, AccountRestoreService>();
            services.AddScoped<IAccountMaintenanceService, AccountMaintenanceService>();
            services.AddSingleton(TimeProvider.System);
            services.AddScoped<IAuditLogServices, AuditLogService>();
            services.AddScoped<ILogoService, LogoService>();

            return services;
        }
        #endregion
    }
}
