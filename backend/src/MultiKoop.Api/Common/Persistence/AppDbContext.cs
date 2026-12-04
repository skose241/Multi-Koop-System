using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Common.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, IAuditCollector? auditCollector = null)
    : DbContext(options)
{
    public DbSet<Person> Persons => Set<Person>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Household> Households => Set<Household>();
    public DbSet<HouseholdResponsible> HouseholdResponsibles => Set<HouseholdResponsible>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Her modülün IEntityTypeConfiguration<> sınıfları bu assembly'den yüklenir.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        ModelRules.EnsureNoFloatingPoint(modelBuilder.Model);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        ModelRules.ApplyConventions(configurationBuilder);

    // Audit: kaydedilmeden hemen önce değişiklik takibinden eski/yeni değerler toplanır; kayıt, işi yapan
    // transaction içinde AuditRecorder tarafından yazılır.
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        auditCollector?.Capture(ChangeTracker);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        auditCollector?.Capture(ChangeTracker);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }
}
