using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Notifications;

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
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();
    public DbSet<TrustedDevice> TrustedDevices => Set<TrustedDevice>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<LoginFailure> LoginFailures => Set<LoginFailure>();
    public DbSet<LoginLock> LoginLocks => Set<LoginLock>();
    public DbSet<OtpRequestJob> OtpRequestJobs => Set<OtpRequestJob>();
    public DbSet<SmsOutboxItem> SmsOutbox => Set<SmsOutboxItem>();
    public DbSet<SmsLogEntry> SmsLog => Set<SmsLogEntry>();
    public DbSet<OtpQuotaReset> OtpQuotaResets => Set<OtpQuotaReset>();
    public DbSet<Notification> Notifications => Set<Notification>();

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
