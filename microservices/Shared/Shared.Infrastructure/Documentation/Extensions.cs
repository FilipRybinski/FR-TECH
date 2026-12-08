using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Shared.Infrastructure.Documentation;

internal static class Extensions
{
    public static IServiceCollection AddDocumentation(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        // The document is the contract the frontend generates its types and Zod schemas from
        // (frontend/openapi, `npm run api:generate`): nullability and required fields must match the JSON.
        services.AddSwaggerGen(options =>
        {
            options.SupportNonNullableReferenceTypes();
            // `ActorDto? Actor`: a reference that may be null (allOf + nullable), not a bare $ref.
            options.UseAllOfToExtendReferenceSchemas();
            // Counts and byte sizes are JSON numbers within 2^53: `integer` without int32/int64,
            // so the frontend gets `number` (not bigint) and no int32 range checks.
            options.MapType<int>(() => new OpenApiSchema { Type = JsonSchemaType.Integer });
            options.MapType<long>(() => new OpenApiSchema { Type = JsonSchemaType.Integer });
            options.SchemaFilter<RequiredNonNullablePropertiesFilter>();
            options.SchemaFilter<AllowedValuesFilter>();
            options.DocumentFilter<OpenApiSchemaAttributeFilter>();
            options.DocumentFilter<HideInternalEndpointsFilter>();
            options.DocumentFilter<OptionalNullableRequestMembersFilter>();
        });
        return services;
    }
}
