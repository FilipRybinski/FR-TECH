using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Shared.Infrastructure.Documentation;

/// <summary>
/// The client writes request bodies and may leave a nullable property out, so in every schema a request body uses
/// (directly or nested) a nullable property is optional again. Responses keep them required
/// (<see cref="RequiredNonNullablePropertiesFilter"/>).
/// </summary>
internal sealed class OptionalNullableRequestMembersFilter : IDocumentFilter
{
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        var schemas = swaggerDoc.Components?.Schemas;
        if (schemas is null || swaggerDoc.Paths is null)
        {
            return;
        }

        var pending = new Stack<IOpenApiSchema>(swaggerDoc.Paths.Values
            .SelectMany(path => path.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
            .SelectMany(operation => operation.RequestBody?.Content?.Values ?? Enumerable.Empty<IOpenApiMediaType>())
            .Select(media => media.Schema)
            .OfType<IOpenApiSchema>());
        var visited = new HashSet<string>();
        while (pending.TryPop(out var schema))
        {
            if (schema is OpenApiSchemaReference reference)
            {
                var id = reference.Reference.Id;
                if (id is null || !visited.Add(id) || !schemas.TryGetValue(id, out var target))
                {
                    continue;
                }

                schema = target;
            }

            if (schema is not OpenApiSchema concrete)
            {
                continue;
            }

            foreach (var (name, property) in concrete.Properties ?? new Dictionary<string, IOpenApiSchema>())
            {
                if (IsNullable(property))
                {
                    concrete.Required?.Remove(name);
                }

                pending.Push(property);
            }

            foreach (var nested in (concrete.AllOf ?? []).Append(concrete.Items).OfType<IOpenApiSchema>())
            {
                pending.Push(nested);
            }
        }
    }

    private static bool IsNullable(IOpenApiSchema schema) =>
        schema.Type is { } type && type.HasFlag(JsonSchemaType.Null);
}
