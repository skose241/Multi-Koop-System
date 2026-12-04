using Microsoft.EntityFrameworkCore;

namespace MultiKoop.Api.Common.Persistence;

/// <summary>Yalnızca Development'ta açılışta bekleyen migration'ları uygular.</summary>
internal sealed class DevelopmentMigrationRunner(IServiceScopeFactory scopeFactory) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
