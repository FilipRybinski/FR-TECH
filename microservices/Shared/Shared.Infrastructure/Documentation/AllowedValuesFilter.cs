using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Shared.Infrastructure.Documentation;

/// <summary>
/// A string with a fixed set of values (<c>[property: AllowedValues("light", "dark")] string Theme</c>) becomes an
/// OpenAPI <c>enum</c>, so the frontend's generated schema is <c>z.enum([...])</c> instead of <c>z.string()</c>.
/// The JSON stays a plain string.
/// </summary>
internal sealed class AllowedValuesFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is not OpenApiSchema { Properties: { Count: > 0 } properties })
        {
            return;
        }

        foreach (var property in context.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var allowed = property.GetCustomAttribute<AllowedValuesAttribute>();
            var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                       ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            if (allowed is null || !properties.TryGetValue(name, out var propertySchema))
            {
                continue;
            }

            // A collection of such strings (IReadOnlyList<string>) gets the enum on its items.
            var target = propertySchema is OpenApiSchema { Items: OpenApiSchema items } ? items : propertySchema as OpenApiSchema;
            if (target is not null)
            {
                target.Enum = allowed.Values.Where(v => v is not null).Select(v => (JsonNode)JsonValue.Create(v!.ToString())!).ToList();
            }
        }
    }
}
