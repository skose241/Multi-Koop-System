using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.System.Features.GetHealth;

namespace MultiKoop.IntegrationTests;

public class HealthTests
{
    private static WebApplicationFactory<Program> CreateFactory(string connectionString) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:Default", connectionString);
            ApiFactory.ApplySecuritySettings(b);
        });

    [DbFact]
    public async Task Health_returns_ok_with_database_ok()
    {
        await using var factory = CreateFactory(DbFactAttribute.ConnectionString!);
        var response = await factory.CreateClient().GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("ok", body.Status);
        Assert.Equal("ok", body.Database);
        Assert.False(string.IsNullOrEmpty(body.Version));
    }

    [DbFact]
    public async Task Migrations_apply_to_test_database()
    {
        await using var factory = CreateFactory(DbFactAttribute.ConnectionString!);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task Unknown_route_returns_problem_details_with_code()
    {
        // DB gerektirmez: bağlantı metni geçersiz olsa da 404 yanıtı üretilir.
        await using var factory = CreateFactory("Host=unused");
        var response = await factory.CreateClient().GetAsync("/api/yok");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"code\":\"not_found\"", json);
    }
}
