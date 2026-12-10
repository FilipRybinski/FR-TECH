using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Shared.Infrastructure.Documentation;

/// <summary>Service-to-service endpoints (<c>…/internal/…</c>, policy <c>Internal</c>) are not part of the public contract.</summary>
internal sealed class HideInternalEndpointsFilter : IDocumentFilter
{
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        foreach (var path in swaggerDoc.Paths.Keys.Where(p => p.Contains("/internal/", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            swaggerDoc.Paths.Remove(path);
        }
    }
}
