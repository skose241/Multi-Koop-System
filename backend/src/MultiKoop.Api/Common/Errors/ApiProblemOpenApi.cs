using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace MultiKoop.Api.Common.Errors;

/// <summary>
/// OpenAPI hata şeması. Gerçek yanıt ProblemDetails'tir (application/problem+json); "code" alanı ve
/// doğrulama hatalarındaki "errors" alanı eklenir. Kod listesi <see cref="ApiErrorCodes"/> sabitlerinden
/// yansımayla üretilir (tek kaynak).
/// </summary>
public static class ApiProblemOpenApi
{
    public const string SchemaName = "ApiProblem";
    public const string CodeSchemaName = "ApiErrorCode";
    public const string ContentType = "application/problem+json";
    public const string BearerSchemeName = "Bearer";

    /// <summary>Tüm uçlara eklenen hata yanıtları. Yetki (401/403) yalnızca yetkilendirme metadata'sı olan uçlara eklenir.</summary>
    public static readonly int[] CommonStatuses = [400, 404, 500];
    public static readonly int[] AuthorizedStatuses = [401, 403];

    public static IReadOnlyList<string> ErrorCodes { get; } = typeof(ApiErrorCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
        .Where(f => f is { IsLiteral: true, IsInitOnly: false } && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToArray();

    public static OpenApiOptions AddApiProblemSchema(this OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Components ??= new OpenApiComponents();
            document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[BearerSchemeName] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Erişim belirteci (JWT). Authorization: Bearer <belirteç>.",
            };

            document.Components.Schemas[CodeSchemaName] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Description = "Makine tarafından okunabilir hata kodu.",
                Enum = ErrorCodes.Select(c => (JsonNode)JsonValue.Create(c)!).ToList(),
            };

            document.Components.Schemas[SchemaName] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "Hata yanıtı (RFC 9457 ProblemDetails + code).",
                Required = new HashSet<string> { "title", "status", "code" },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["type"] = new OpenApiSchema { Type = JsonSchemaType.String },
                    ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
                    ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                    ["detail"] = new OpenApiSchema { Type = JsonSchemaType.String },
                    ["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String },
                    ["code"] = new OpenApiSchemaReference(CodeSchemaName, document),
                    ["existingRecord"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Description = "Yalnızca süt kaydı çakışmasında (milk_record_exists / client_id_conflict): mevcut kaydın bilgisi.",
                        Properties = new Dictionary<string, IOpenApiSchema>
                        {
                            ["id"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                            ["collectionDate"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "date" },
                            ["session"] = new OpenApiSchema { Type = JsonSchemaType.String },
                            ["kg"] = new OpenApiSchema { Type = JsonSchemaType.Number, Format = "double" },
                            ["recordedAt"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "date-time" },
                            ["recordedByMe"] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
                        },
                    },
                    ["existingAdvanceId"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String, Format = "uuid",
                        Description = "Yalnızca advance_open_exists yanıtında: hanenin mevcut açık (beklemede/onaylı) avans talebinin kimliği.",
                    },
                    ["existingSaleId"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String, Format = "uuid",
                        Description = "Yalnızca receipt_no_exists yanıtında: aynı fiş numaralı mevcut veresiye satışın kimliği.",
                    },
                    ["errors"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Description = "Yalnızca doğrulama hatalarında: alan adı (camelCase) -> mesajlar.",
                        AdditionalProperties = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Array,
                            Items = new OpenApiSchema { Type = JsonSchemaType.String },
                        },
                    },
                },
            };
            return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, context, _) =>
        {
            var document = context.Document;
            var statuses = CommonStatuses.AsEnumerable();
            var endpointMetadata = context.Description.ActionDescriptor.EndpointMetadata;
            if (endpointMetadata.OfType<IAuthorizeData>().Any() && !endpointMetadata.OfType<IAllowAnonymous>().Any())
            {
                statuses = statuses.Concat(AuthorizedStatuses);
                operation.Security ??= new List<OpenApiSecurityRequirement>();
                operation.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(BearerSchemeName, document)] = new List<string>(),
                });
            }

            // Hız sınırlı (giriş akışları) uçlar 429 döner; anonim olanlar kimlik bilgisi/oturum hatasında 401 de döner.
            if (endpointMetadata.OfType<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>().Any())
            {
                statuses = statuses.Concat([429]);
                if (!statuses.Contains(401)) statuses = statuses.Concat([401]);
            }

            operation.Responses ??= new OpenApiResponses();
            foreach (var status in statuses)
            {
                var key = status.ToString();
                if (operation.Responses.ContainsKey(key)) continue;
                operation.Responses[key] = new OpenApiResponse
                {
                    Description = ApiProblems.TitleForStatus(status),
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        [ContentType] = new OpenApiMediaType
                        {
                            Schema = new OpenApiSchemaReference(SchemaName, document),
                        },
                    },
                };
            }
            return Task.CompletedTask;
        });
        return options;
    }
}
