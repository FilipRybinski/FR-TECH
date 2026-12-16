using Identity.Application.Services;
using Identity.Core.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure.Clients;

internal static class Extensions
{
    public static IServiceCollection AddClients(this IServiceCollection services, IConfiguration configuration)
    {
        // SessionsUrl is checked at startup: the "new sign-in" e-mail must not go out without its link.
        services.AddOptions<AccountLinksConfiguration>()
            .Bind(configuration.GetRequiredSection(nameof(AccountLinksConfiguration)))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AccountLinksConfiguration>, AccountLinksValidator>();
        services.AddSingleton<IValidateOptions<AccountLinksConfiguration>, TwoFactorDisableLinksValidator>();
        // Optional: without the section the default version from TermsConfiguration is saved.
        services.Configure<TermsConfiguration>(configuration.GetSection(nameof(TermsConfiguration)));
        services.AddScoped<IActionTokensClient, ActionTokensClient>();
        return services;
    }
}
