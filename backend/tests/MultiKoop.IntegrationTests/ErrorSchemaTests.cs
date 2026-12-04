using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MultiKoop.IntegrationTests;

public class ErrorSchemaTests
{
    private static WebApplicationFactory<Program> Factory(string env = "Testing", string conn = "Host=unused") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(env);
            b.UseSetting("ConnectionStrings:Default", conn);
            ApiFactory.ApplySecuritySettings(b);
        });

    private static JsonObject LoadCommittedOpenApi()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "openapi", "multikoop.json")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return JsonNode.Parse(File.ReadAllText(Path.Combine(dir.FullName, "openapi", "multikoop.json")))!.AsObject();
    }

    [Fact]
    public async Task Real_404_response_matches_ApiProblem_schema()
    {
        var schema = LoadCommittedOpenApi()["components"]!["schemas"]!;
        var problem = schema["ApiProblem"]!;
        var properties = problem["properties"]!.AsObject().Select(p => p.Key).ToHashSet();
        var required = problem["required"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        var codes = schema["ApiErrorCode"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();

        await using var factory = Factory();
        var response = await factory.CreateClient().GetAsync("/api/yok");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var fields = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();

        Assert.All(fields, f => Assert.Contains(f, properties));        // yanıtta şemada olmayan alan yok
        Assert.All(required, r => Assert.Contains(r, fields));          // zorunlu alanların hepsi yanıtta
        Assert.Equal(404, doc.RootElement.GetProperty("status").GetInt32());
        Assert.Contains(doc.RootElement.GetProperty("code").GetString(), codes);
    }

    [Fact]
    public void Committed_openapi_documents_error_responses_on_all_operations()
    {
        var paths = LoadCommittedOpenApi()["paths"]!.AsObject();
        foreach (var path in paths)
        foreach (var op in path.Value!.AsObject())
        {
            var responses = op.Value!["responses"]!.AsObject();
            foreach (var status in new[] { "400", "404", "500" })
                Assert.Equal("#/components/schemas/ApiProblem",
                    (string?)responses[status]?["content"]?["application/problem+json"]?["schema"]?["$ref"]);
        }
    }

    [Fact]
    public void Production_without_connection_string_fails_at_startup_with_clear_message()
    {
        using var factory = Factory(env: "Production", conn: "");
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("ConnectionStrings__Default", ex.ToString());
    }

    [Fact]
    public void Committed_openapi_defines_bearer_scheme_and_401_403_on_protected_operations_but_not_on_health()
    {
        var doc = LoadCommittedOpenApi();
        Assert.Equal("bearer", (string?)doc["components"]!["securitySchemes"]!["Bearer"]!["scheme"]);
        var paths = doc["paths"]!.AsObject();
        foreach (var path in paths)
        foreach (var op in path.Value!.AsObject())
        {
            var responses = op.Value!["responses"]!.AsObject();
            // Anonim uçlar: sağlık ve giriş akışları (change-pin korumalıdır). Anonim giriş uçları 401/429 döner ama bearer güvenliği ve 403 yoktur.
            var anonymous = path.Key == "/api/health" || (path.Key.StartsWith("/api/auth/") && path.Key != "/api/auth/change-pin");
            var protectedOp = !anonymous;
            Assert.Equal(protectedOp, responses.ContainsKey("403"));
            Assert.Equal(protectedOp, op.Value!["security"] is not null);
            if (protectedOp) Assert.True(responses.ContainsKey("401"));
            if (path.Key == "/api/health") Assert.False(responses.ContainsKey("401"));
            if (path.Key.StartsWith("/api/auth/")) Assert.True(responses.ContainsKey("429"), path.Key);
        }
        Assert.NotNull(paths["/api/households"]);
        Assert.NotNull(paths["/api/households/import/apply"]);
    }

    [Fact]
    public void Demo_seed_cannot_be_enabled_outside_development()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("ConnectionStrings:Default", "Host=unused");
            b.UseSetting("Seed:Demo:Enabled", "true");
        });
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Seed:Demo", ex.ToString());
    }
}
