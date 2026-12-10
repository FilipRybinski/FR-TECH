using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Shared.Infrastructure.Documentation;

/// <summary>
/// Build-time OpenAPI generation (<c>dotnet build -p:OpenApiGenerateDocuments=true</c>, run by
/// <c>npm run api:spec</c> in <c>frontend/</c>) starts the app's host through <c>GetDocument.Insider</c>.
/// Start-up work that needs Postgres, RabbitMQ or another service must not run then.
/// </summary>
public static class DocumentGeneration
{
    /// <summary>True while <c>GetDocument.Insider</c> reads the API description (the pattern Microsoft documents).</summary>
    public static bool IsRunning { get; } = Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    /// <summary><see cref="ServiceCollectionHostedServiceExtensions.AddHostedService{T}(IServiceCollection)"/>, skipped during document generation.</summary>
    public static IServiceCollection AddRuntimeHostedService<T>(this IServiceCollection services) where T : class, IHostedService =>
        IsRunning ? services : services.AddHostedService<T>();
}
