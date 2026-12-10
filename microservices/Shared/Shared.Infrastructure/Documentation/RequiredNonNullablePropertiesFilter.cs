using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Shared.Infrastructure.Documentation;

/// <summary>
/// The API writes every property, nulls included, so every property is required (<c>string?</c> becomes
/// <c>string | null</c>, not optional) unless it is skipped when null (<c>[JsonIgnore(Condition = WhenWritingNull)]</c>).
/// Request bodies are relaxed again by <see cref="OptionalNullableRequestMembersFilter"/>.
/// </summary>
internal sealed class RequiredNonNullablePropertiesFilter : ISchemaFilter
{
    private readonly NullabilityInfoContext nullability = new();

    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is not OpenApiSchema concrete || concrete.Properties is not { Count: > 0 } properties)
        {
            return;
        }

        foreach (var property in context.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                       ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            if (!properties.ContainsKey(name) || !AlwaysPresent(property))
            {
                continue;
            }

            concrete.Required ??= new HashSet<string>();
            concrete.Required.Add(name);
        }
    }

    private bool AlwaysPresent(PropertyInfo property) =>
        nullability.Create(property).ReadState == NullabilityState.NotNull
        || property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.WhenWritingNull;
}
