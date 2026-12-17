using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Milk.Domain;
using MultiKoop.Api.Modules.Prices.Domain;
using MultiKoop.Api.Modules.Settlement.Domain;
using MultiKoop.Api.Modules.Veterinary.Domain;
using MultiKoop.Api.Modules.Shop.Domain;
using MultiKoop.Api.Modules.Advance.Domain;
using MultiKoop.Api.Modules.Cash.Domain;
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Reservations.Domain;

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
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<PushOutboxItem> PushOutbox => Set<PushOutboxItem>();
    public DbSet<PushTicket> PushTickets => Set<PushTicket>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<SettlementPeriod> SettlementPeriods => Set<SettlementPeriod>();
    public DbSet<PeriodSettings> PeriodSettings => Set<PeriodSettings>();
    public DbSet<SettlementRun> SettlementRuns => Set<SettlementRun>();
    public DbSet<SettlementLine> SettlementLines => Set<SettlementLine>();
    public DbSet<PriceItem> PriceItems => Set<PriceItem>();
    public DbSet<PriceVersion> PriceVersions => Set<PriceVersion>();
    public DbSet<MilkRecord> MilkRecords => Set<MilkRecord>();
    public DbSet<MilkCorrection> MilkCorrections => Set<MilkCorrection>();
    public DbSet<MilkRoute> MilkRoutes => Set<MilkRoute>();
    public DbSet<MilkRouteHousehold> MilkRouteHouseholds => Set<MilkRouteHousehold>();
    public DbSet<MilkRouteCollector> MilkRouteCollectors => Set<MilkRouteCollector>();
    public DbSet<Animal> Animals => Set<Animal>();
    public DbSet<AnimalOwnership> AnimalOwnerships => Set<AnimalOwnership>();
    public DbSet<VetCustomer> VetCustomers => Set<VetCustomer>();
    public DbSet<VetPriceItem> VetPriceItems => Set<VetPriceItem>();
    public DbSet<VetPriceVersion> VetPriceVersions => Set<VetPriceVersion>();
    public DbSet<VetRecord> VetRecords => Set<VetRecord>();
    public DbSet<VetRecordLine> VetRecordLines => Set<VetRecordLine>();
    public DbSet<VetRecordAnimal> VetRecordAnimals => Set<VetRecordAnimal>();
    public DbSet<VetRecordRevision> VetRecordRevisions => Set<VetRecordRevision>();
    public DbSet<VetPayment> VetPayments => Set<VetPayment>();
    public DbSet<VetPaymentAllocation> VetPaymentAllocations => Set<VetPaymentAllocation>();
    public DbSet<VetReminder> VetReminders => Set<VetReminder>();
    public DbSet<VetAnimalNote> VetAnimalNotes => Set<VetAnimalNote>();
    public DbSet<CreditSale> CreditSales => Set<CreditSale>();
    public DbSet<AdvanceRequest> AdvanceRequests => Set<AdvanceRequest>();
    public DbSet<AdvanceSettings> AdvanceSettings => Set<AdvanceSettings>();
    public DbSet<CashDay> CashDays => Set<CashDay>();
    public DbSet<CashMovement> CashMovements => Set<CashMovement>();
    public DbSet<WaterPool> WaterPools => Set<WaterPool>();
    public DbSet<PoolStatusChange> PoolStatusChanges => Set<PoolStatusChange>();
    public DbSet<ReservationResource> ReservationResources => Set<ReservationResource>();
    public DbSet<ReservationSettings> ReservationSettings => Set<ReservationSettings>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<ReservationCorrection> ReservationCorrections => Set<ReservationCorrection>();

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
        PushOutboxItem.EnqueueNew(this); // audit'ten sonra: kuyruk satırı işlem kaydına girmez
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        auditCollector?.Capture(ChangeTracker);
        PushOutboxItem.EnqueueNew(this);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }
}
