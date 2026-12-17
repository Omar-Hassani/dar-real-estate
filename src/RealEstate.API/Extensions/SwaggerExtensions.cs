using System.Reflection;
using Asp.Versioning.ApiExplorer;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RealEstate.API.Extensions;

public static class SwaggerExtensions
{
    public static IServiceCollection AddSwaggerDocumentation(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddTransient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerOptions>();
        services.AddSwaggerGen(o =>
        {
            o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "Paste the access token (without the 'Bearer ' prefix)."
            });
            o.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = []
            });

            // XML comments of the API (controllers) and Application (DTOs) assemblies.
            foreach (var assembly in new[] { Assembly.GetExecutingAssembly(), typeof(Application.DependencyInjection).Assembly })
            {
                var xml = Path.Combine(AppContext.BaseDirectory, $"{assembly.GetName().Name}.xml");
                if (File.Exists(xml)) o.IncludeXmlComments(xml, includeControllerXmlComments: true);
            }

            // Mirror C# nullability: "string" is non-null, "string?" is nullable (accurate types for the Angular client).
            o.SupportNonNullableReferenceTypes();
            o.OperationFilter<AcceptLanguageHeaderFilter>();
            o.SchemaFilter<FlagsEnumSchemaFilter>();
            o.OperationFilter<StandardErrorResponsesFilter>();
            o.CustomSchemaIds(SchemaId);
        });
        return services;
    }

    public static WebApplication UseSwaggerDocumentation(this WebApplication app)
    {
        app.UseSwagger();
        app.UseSwaggerUI(o =>
        {
            var provider = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();
            foreach (var d in provider.ApiVersionDescriptions)
                o.SwaggerEndpoint($"/swagger/{d.GroupName}/swagger.json", $"RealEstate API {d.GroupName.ToUpperInvariant()}");
            o.DocumentTitle = "RealEstate API";
            o.EnablePersistAuthorization();
            o.DisplayRequestDuration();
        });
        return app;
    }

    /// <summary>
    /// Readable schema ids, also used as type names by the Angular client generator:
    /// Listings.ListingCardDto, PagedResultOfListings.ListingCardDto, ApiResponseOfAuth.AuthResponse ...
    /// </summary>
    private static string SchemaId(Type type)
    {
        static string Clean(string name) => name
            .Replace("RealEstate.Application.Features.", string.Empty)
            .Replace("RealEstate.Application.Common.Pagination.", string.Empty)
            .Replace("RealEstate.API.Contracts.", string.Empty)
            .Replace("RealEstate.Domain.Enums.", "Enums.")
            .Replace("System.", string.Empty)
            .Replace('+', '.');

        if (!type.IsGenericType) return Clean(type.FullName ?? type.Name);

        var baseName = Clean(type.GetGenericTypeDefinition().FullName!);
        baseName = baseName[..baseName.IndexOf('`')];
        return $"{baseName}Of{string.Join("And", type.GetGenericArguments().Select(SchemaId))}";
    }

    /// <summary>
    /// Documents the shared error envelope on every operation. Declared here instead of [ProducesResponseType]
    /// on the base controller, because such attributes stop ApiExplorer from inferring the 200 type from ActionResult&lt;T&gt;.
    /// </summary>
    private sealed class StandardErrorResponsesFilter : IOperationFilter
    {
        private static readonly (string Code, string Description)[] Errors =
        [
            ("400", "Validation error"), ("401", "Not signed in"), ("403", "Forbidden"),
            ("404", "Not found"), ("422", "Business rule violated"), ("429", "Too many requests"), ("500", "Unexpected error")
        ];

        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            var schema = context.SchemaGenerator.GenerateSchema(typeof(Contracts.ApiResponse<object>), context.SchemaRepository);
            foreach (var (code, description) in Errors)
            {
                if (operation.Responses.ContainsKey(code)) continue;
                operation.Responses[code] = new OpenApiResponse
                {
                    Description = description,
                    Content = { ["application/json"] = new OpenApiMediaType { Schema = schema } }
                };
            }
        }
    }

    /// <summary>One Swagger document per API version.</summary>
    private sealed class ConfigureSwaggerOptions(IApiVersionDescriptionProvider provider) : IConfigureOptions<SwaggerGenOptions>
    {
        public void Configure(SwaggerGenOptions options)
        {
            foreach (var d in provider.ApiVersionDescriptions)
            {
                options.SwaggerDoc(d.GroupName, new OpenApiInfo
                {
                    Title = "RealEstate API — منصة العقارات السورية",
                    Version = d.ApiVersion.ToString(),
                    Description = "Bilingual (ar/en) real-estate platform API. Send Accept-Language: ar | en. " +
                                  "All responses use the ApiResponse envelope { success, data, message, errors, traceId }." +
                                  (d.IsDeprecated ? " (deprecated)" : string.Empty)
                });
            }
        }
    }

    /// <summary>Adds an optional Accept-Language header to every operation in Swagger UI.</summary>
    private sealed class AcceptLanguageHeaderFilter : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = "Accept-Language",
                In = ParameterLocation.Header,
                Required = false,
                Schema = new OpenApiSchema
                {
                    Type = "string",
                    Default = new OpenApiString("ar"),
                    Enum = [new OpenApiString("ar"), new OpenApiString("en")]
                }
            });
        }
    }

    /// <summary>Documents [Flags] enums as arrays of names (matches FlagsEnumArrayConverterFactory).</summary>
    private sealed class FlagsEnumSchemaFilter : ISchemaFilter
    {
        public void Apply(OpenApiSchema schema, SchemaFilterContext context)
        {
            var type = Nullable.GetUnderlyingType(context.Type) ?? context.Type;
            if (!type.IsEnum || !type.IsDefined(typeof(FlagsAttribute), false)) return;

            var names = Enum.GetValues(type).Cast<object>()
                .Where(v => Convert.ToInt64(v) != 0)
                .Select(v => (IOpenApiAny)new OpenApiString(v.ToString()))
                .ToList();

            schema.Type = "array";
            schema.Format = null;
            schema.Enum = [];
            schema.Items = new OpenApiSchema { Type = "string", Enum = names };
        }
    }
}
