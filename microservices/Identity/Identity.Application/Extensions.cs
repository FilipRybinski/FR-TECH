using System.Reflection;
using Identity.Application.Handlers;
using Identity.Application.Services;
using Identity.Application.Validators;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shared.Application.CQRS;

namespace Identity.Application;

public static class Extensions
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddCQRS(Assembly.GetExecutingAssembly());
        services.AddHandlers();
        services.AddValidators();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAccountEmails, AccountEmails>();
        services.AddScoped<ISignInCodeEmails, SignInCodeEmails>();
        services.AddScoped<Security.EmailSignInCodes>();
        services.AddScoped<Admin.AdminUserChanges>();
        services.AddScoped<Admin.ExpiredBlocksLifter>();
        services.AddScoped<Security.SessionService>();
        services.AddScoped<Security.NewSignInAlert>();
        services.AddScoped<Security.KnownBrowserScope>();
        services.AddScoped<Security.SignInThrottle>();
        services.AddScoped<Security.SignInFlow>();
        services.AddScoped<Security.MailboxSignUp>();
        services.AddScoped<Security.SignUpTicketSecrets>();
        services.AddScoped<Security.SignInCodeCheck>();
        services.AddScoped<Services.SignUpEmails>();
        services.AddScoped<Security.TwoFactorCodes>();
        services.AddScoped<Security.ReauthProofs>();
        services.AddScoped<Account.AccountActions>();
        services.AddScoped<Account.TwoFactorDisableLinkMails>();
        services.AddScoped<Account.TwoFactorDisableExecutor>();
        services.AddScoped<Account.AccountLifecycle>();
        return services;
    }
}
