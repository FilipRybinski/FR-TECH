using Swashbuckle.AspNetCore.SwaggerGen;

namespace Shared.Infrastructure.Documentation;

/// <summary>
/// Adds a type to the OpenAPI components although no action declares it as its response: the second shape of a
/// response that has two (SignIn: the user or <c>SignInStepDto</c>), or a SignalR event payload. Put it on the
/// action or the controller; the frontend then gets the type and its Zod schema from <c>npm run api:generate</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class OpenApiSchemaAttribute(Type type) : Attribute
{
    public Type Type { get; } = type;
}

/// <summary>Generates the schemas named by <see cref="OpenApiSchemaAttribute"/>.</summary>
internal sealed class OpenApiSchemaAttributeFilter : IDocumentFilter
{
    public void Apply(Microsoft.OpenApi.OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        var types = context.ApiDescriptions
            .Select(d => d.ActionDescriptor)
            .OfType<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()
            .SelectMany(a => a.MethodInfo.GetCustomAttributes(typeof(OpenApiSchemaAttribute), true)
                .Concat(a.ControllerTypeInfo.GetCustomAttributes(typeof(OpenApiSchemaAttribute), true)))
            .Cast<OpenApiSchemaAttribute>()
            .Select(a => a.Type)
            .Distinct();
        foreach (var type in types)
        {
            context.SchemaGenerator.GenerateSchema(type, context.SchemaRepository);
        }
    }
}
