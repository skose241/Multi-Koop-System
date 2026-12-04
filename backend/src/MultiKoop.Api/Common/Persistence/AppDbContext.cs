using Microsoft.EntityFrameworkCore;

namespace MultiKoop.Api.Common.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Her modülün IEntityTypeConfiguration<> sınıfları bu assembly'den yüklenir.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        ModelRules.EnsureNoFloatingPoint(modelBuilder.Model);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        ModelRules.ApplyConventions(configurationBuilder);
}
