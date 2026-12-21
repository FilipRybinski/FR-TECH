using System.Text.Json;
using Microsoft.OpenApi;
using Shared.Infrastructure.Documentation;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace FrTech.Shared.Tests.Unit;

/// <summary>The OpenAPI document is the source of the frontend's generated contracts (docs/API-CONTRACTS.md).</summary>
public sealed class DocumentationTests
{
    private sealed record SampleDto(Guid Id, string Email, string? PendingEmail, bool Enabled, int? Count, DateTime CreatedAt);

    private sealed record SampleWithSkippedDto(
        string Code,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? Details);

    private static IReadOnlyList<string> Required(Type type)
    {
        var generator = new SchemaGenerator(
            new SchemaGeneratorOptions
            {
                SupportNonNullableReferenceTypes = true,
                SchemaFilters = { new RequiredNonNullablePropertiesFilter() },
            },
            new JsonSerializerDataContractResolver(new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var repository = new SchemaRepository();
        generator.GenerateSchema(type, repository);
        return repository.Schemas[type.Name].Required?.Order().ToList() ?? [];
    }

    [Fact]
    public void Every_member_of_a_response_is_required_nulls_included()
    {
        Assert.Equal(["count", "createdAt", "email", "enabled", "id", "pendingEmail"], Required(typeof(SampleDto)));
    }

    [Fact]
    public void A_request_body_may_leave_out_its_nullable_members()
    {
        var schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["email"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["reason"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
            },
            Required = new HashSet<string> { "email", "reason" },
        };
        var document = new OpenApiDocument
        {
            Components = new OpenApiComponents { Schemas = new Dictionary<string, IOpenApiSchema> { ["SampleRequest"] = schema } },
        };
        document.Paths = new OpenApiPaths
        {
            ["/Sample"] = new OpenApiPathItem
            {
                Operations = new Dictionary<HttpMethod, OpenApiOperation>
                {
                    [HttpMethod.Post] = new()
                    {
                        RequestBody = new OpenApiRequestBody
                        {
                            Content = new Dictionary<string, IOpenApiMediaType>
                            {
                                ["application/json"] = new OpenApiMediaType { Schema = new OpenApiSchemaReference("SampleRequest", document) },
                            },
                        },
                    },
                },
            },
        };

        new OptionalNullableRequestMembersFilter().Apply(document, null!);

        Assert.Equal(["email"], schema.Required);
    }

    [Fact]
    public void A_member_skipped_when_null_stays_optional()
    {
        Assert.Equal(["code"], Required(typeof(SampleWithSkippedDto)));
    }

    [Fact]
    public void Internal_endpoints_are_left_out()
    {
        var document = new OpenApiDocument
        {
            Paths = new OpenApiPaths
            {
                ["/Identity/Account"] = new OpenApiPathItem(),
                ["/Identity/internal/users/{id}"] = new OpenApiPathItem(),
            },
        };

        new HideInternalEndpointsFilter().Apply(document, null!);

        Assert.Equal(["/Identity/Account"], document.Paths.Keys);
    }
}
