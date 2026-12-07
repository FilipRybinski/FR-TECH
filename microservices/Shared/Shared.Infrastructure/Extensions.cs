using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using InternalClient;
using Shared.Application.Routes;
using Shared.Core.Configuration;
using Shared.Infrastructure.Authorization;
using Shared.Infrastructure.Documentation;
using Shared.Infrastructure.Exceptions;
using Shared.Infrastructure.Exceptions.Middleware;
using Shared.Infrastructure.Localization;
using Shared.Infrastructure.Validation;
using Shared.Infrastructure.Serialization;

namespace Shared.Infrastructure;

public static class Extensions
{
    public static IServiceCollection AddSharedInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CookieSettingsConfiguration>(configuration.GetRequiredSection(nameof(CookieSettingsConfiguration)));
        services.Configure<RoutesConfiguration>(configuration.GetRequiredSection(nameof(RoutesConfiguration)));
        services.AddDocumentation();
        
        services.ConfigureAuthorization(configuration);
        services.AddExceptionMiddleware();
        services.AddSharedLocalization();
        services.AddRequestValidation();
        services.AddInternalClient();
        services.AddSingleton<IRoutes, Routes.Routes>();

        // API responses (MVC) and error bodies (minimal JSON) write stored UTC times with "Z".
        services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o => o.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter()));
        services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o => o.SerializerOptions.Converters.Add(new UtcDateTimeConverter()));

        return services;
    }

    public static WebApplication UseSharedInfrastructure(this WebApplication app)
    {
        Culture.Culture.ConfigureCulture("en");
        app.UseSharedLocalization();
        // The API description is a development aid: production does not publish the list of endpoints.
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }
        app.UseMiddleware<ExceptionMiddleware>();
        app.UseHttpsRedirection();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();

        return app;
    }
    
    public static T GetOptions<T>(this IConfiguration configuration, string sectionName) where T : class, new()
    {
        var options = new T();
        var section = configuration.GetSection(sectionName);
        section.Bind(options);
        return options;
    }
}