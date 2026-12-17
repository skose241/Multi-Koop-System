using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Prices.Domain;

namespace MultiKoop.Api.Modules.Reservations.Domain;

/// <summary>Rezervasyon kaynağı türü: kuyu (su) ya da makine. İkisi de aynı motoru kullanır.</summary>
public enum ResourceKind { Well, Machine }

/// <summary>
/// Rezervasyon durumu. Pending -> Approved | Rejected | Cancelled | Expired; Approved -> Completed | NotUsed | Cancelled; Completed -> NotUsed (geri alma).
/// Yalnızca Pending ve Approved saati tutar (DB exclusion constraint); diğerleri son durumdur.
/// </summary>
public enum ReservationStatus { Pending, Approved, Rejected, Cancelled, Expired, Completed, NotUsed }

/// <summary>Havuzdaki su durumu (sucu girer): yeterli / az / yok. "Yok" iken o havuzun kuyularına yeni talep ve onay yapılamaz.</summary>
public enum PoolWaterStatus { Sufficient, Low, None }

/// <summary>Kuyuların bağlı olduğu havuz. Silinmez, pasifleştirilir.</summary>
public sealed class WaterPool
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public PoolWaterStatus WaterStatus { get; set; } = PoolWaterStatus.Sufficient;
    public DateTimeOffset? StatusChangedAt { get; set; }
    public Guid? StatusChangedByUserId { get; set; }
    public string? StatusNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Havuz durumu geçmişi (yalnızca eklenir): kim, ne zaman, not.</summary>
public sealed class PoolStatusChange
{
    public Guid Id { get; set; }
    public Guid PoolId { get; set; }
    public PoolWaterStatus Status { get; set; }
    public string? Note { get; set; }
    public Guid ChangedByUserId { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

/// <summary>
/// Rezervasyon kaynağı: kuyu (bir havuza bağlı) ya da makine. Silinmez, pasifleştirilir. <see cref="MaxHours"/> / <see cref="MinGapHours"/> yalnızca
/// makine içindir (boşsa sınır yok); su sınırları kooperatif ayarındadır. Her kaynağın bir fiyat kalemi vardır (kuyular ortak "water", makine kendi kalemi).
/// </summary>
public sealed class ReservationResource
{
    public Guid Id { get; set; }
    public ResourceKind Kind { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public Guid? PoolId { get; set; }
    public decimal? MaxHours { get; set; }
    public int? MinGapHours { get; set; }
    public Guid PriceItemId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Tek satırlık (Id=1) kooperatif ayarı: su sınırları ve rezervasyon penceresi. Yalnızca yeni talep/onay/iptal kararlarını etkiler.</summary>
public sealed class ReservationSettings
{
    public const int SingletonId = 1;
    public int Id { get; set; } = SingletonId;
    public decimal WaterMaxHours { get; set; }
    public int WaterMinGapHours { get; set; }
    public int HorizonDays { get; set; }
    public int FarmerCancelHoursBefore { get; set; }
    /// <summary>Bir hanenin aynı makinede aynı anda sahip olabileceği açık (geçerli bekleyen ya da onaylı, bitişi gelecekte) iş sayısı; çalışan gerekçeyle aşar. Su için yok.</summary>
    public int MachineMaxOpenRequests { get; set; } = 2;
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

/// <summary>
/// Rezervasyon (su + makine). <see cref="StartAt"/>/<see cref="EndAt"/> güncel (onaylanan) saattir; ilk istenen saat <c>Requested*</c> alanlarında saklanır.
/// Gerçek kullanım <c>Actual*</c> alanlarındadır (rezervasyondan ayrıdır; rezervasyonla çakışması kayıt girişini engellemez).
/// </summary>
public sealed class Reservation
{
    public Guid Id { get; set; }
    public Guid? ClientId { get; set; }
    public Guid ResourceId { get; set; }
    public ResourceKind Kind { get; set; }
    public Guid HouseholdId { get; set; }
    public ReservationStatus Status { get; set; }

    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public DateTimeOffset RequestedStartAt { get; set; }
    public DateTimeOffset RequestedEndAt { get; set; }
    public Guid RequestedResourceId { get; set; }
    public string? Note { get; set; }

    public Guid RequestedByUserId { get; set; }
    public DateTimeOffset RequestedAt { get; set; }

    public Guid? DecidedByUserId { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    /// <summary>Red gerekçesi ya da onay notu.</summary>
    public string? DecisionNote { get; set; }
    /// <summary>Onaylayan, talebi açan kişiyse ya da talep onaylayanın kendi hanesine aitse true ("kendi talebini onayladı").</summary>
    public bool SelfApproved { get; set; }

    /// <summary>Makine işinin operatörü (onayda atanır; yalnızca makine).</summary>
    public Guid? OperatorUserId { get; set; }
    public Guid? OperatorAssignedByUserId { get; set; }

    /// <summary>Üst sınır / ara süresi çalışan tarafından gerekçeyle aşıldı (çiftçi aşamaz). Süzülebilir.</summary>
    public bool ExceededLimit { get; set; }
    public string? ExceedReason { get; set; }
    public Guid? ExceededByUserId { get; set; }
    /// <summary>Aşımı yapan çalışan kendi hanesi için yaptı ("kendi talebi" işareti).</summary>
    public bool ExceededForSelf { get; set; }
    /// <summary>Aşılan sınırın türü ve şiddeti (onayda saat/kaynak değişince eski gerekçenin hâlâ geçerli olup olmadığına karar vermek için): süre (saat), ara süresi eksiği (saat), açık iş sayısı.</summary>
    public bool ExceedMaxDuration { get; set; }
    public bool ExceedMinGap { get; set; }
    public bool ExceedOpenLimit { get; set; }
    public decimal? ExceededHours { get; set; }
    public decimal? ExceededGapShortfallHours { get; set; }
    public int? ExceededOpenCount { get; set; }

    public DateTimeOffset? ExpiredAt { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }

    // ---- Gerçekleşen kullanım ----
    public DateTimeOffset? ActualStartAt { get; set; }
    public decimal? ActualHours { get; set; }
    public Guid? CompletedByUserId { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>İşlem anındaki saat ücreti (snapshot) ve tutar; ücret 0 ise tutar 0 ve cari kayıt yok.</summary>
    public decimal? UnitPrice { get; set; }
    public decimal? ChargeAmount { get; set; }
    /// <summary>Güncel cari kaydı (revizyon <see cref="LedgerRevision"/>); FK yok (defter yalnızca eklenir).</summary>
    public Guid? LedgerEntryId { get; set; }
    public int LedgerRevision { get; set; }
    public int CorrectionCount { get; set; }
    /// <summary>Kullanım gününün dönemi kapandığı için borç şimdiki açık döneme "geç girilen kullanım" olarak yazıldı.</summary>
    public bool LateEntered { get; set; }

    public Guid? NotUsedByUserId { get; set; }
    public DateTimeOffset? NotUsedAt { get; set; }
    public string? NotUsedReason { get; set; }
    public Guid? ReversalEntryId { get; set; }

    public static bool HoldsSlot(ReservationStatus s) => s is ReservationStatus.Pending or ReservationStatus.Approved;
}

/// <summary>Tamamlanmış rezervasyonun düzeltme/geri alma geçmişi (yalnızca eklenir): eski değer, yeni değer, gerekçe, düzelten.</summary>
public sealed class ReservationCorrection
{
    public Guid Id { get; set; }
    public Guid ReservationId { get; set; }
    public int Revision { get; set; }
    public ReservationStatus OldStatus { get; set; }
    public ReservationStatus NewStatus { get; set; }
    public DateTimeOffset? OldActualStartAt { get; set; }
    public decimal? OldActualHours { get; set; }
    public decimal? OldChargeAmount { get; set; }
    public DateTimeOffset? NewActualStartAt { get; set; }
    public decimal? NewActualHours { get; set; }
    public decimal? NewChargeAmount { get; set; }
    public string Reason { get; set; } = "";
    public Guid CorrectedByUserId { get; set; }
    public DateTimeOffset CorrectedAt { get; set; }
}

internal sealed class WaterPoolConfiguration : IEntityTypeConfiguration<WaterPool>
{
    public void Configure(EntityTypeBuilder<WaterPool> b)
    {
        b.ToTable("water_pools");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.WaterStatus).HasConversion<string>().HasMaxLength(12).IsRequired();
        b.Property(x => x.StatusNote).HasMaxLength(300);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.StatusChangedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_water_pools_name");
    }
}

internal sealed class PoolStatusChangeConfiguration : IEntityTypeConfiguration<PoolStatusChange>
{
    public void Configure(EntityTypeBuilder<PoolStatusChange> b)
    {
        b.ToTable("pool_status_changes");
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(12).IsRequired();
        b.Property(x => x.Note).HasMaxLength(300);
        b.HasOne<WaterPool>().WithMany().HasForeignKey(x => x.PoolId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.PoolId, x.ChangedAt });
    }
}

internal sealed class ReservationResourceConfiguration : IEntityTypeConfiguration<ReservationResource>
{
    public void Configure(EntityTypeBuilder<ReservationResource> b)
    {
        b.ToTable("reservation_resources", t =>
        {
            t.HasCheckConstraint("ck_reservation_resources_pool", "(kind = 'Well') = (pool_id IS NOT NULL)");
            t.HasCheckConstraint("ck_reservation_resources_limits", "kind = 'Machine' OR (max_hours IS NULL AND min_gap_hours IS NULL)");
            t.HasCheckConstraint("ck_reservation_resources_max_hours", "max_hours IS NULL OR max_hours >= 1");
            t.HasCheckConstraint("ck_reservation_resources_min_gap", "min_gap_hours IS NULL OR min_gap_hours >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.Note).HasMaxLength(300);
        b.HasOne<WaterPool>().WithMany().HasForeignKey(x => x.PoolId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PriceItem>().WithMany().HasForeignKey(x => x.PriceItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.Kind, x.Name }).IsUnique().HasDatabaseName("ux_reservation_resources_name");
    }
}

internal sealed class ReservationSettingsConfiguration : IEntityTypeConfiguration<ReservationSettings>
{
    public void Configure(EntityTypeBuilder<ReservationSettings> b)
    {
        b.ToTable("reservation_settings", t =>
        {
            t.HasCheckConstraint("ck_reservation_settings_values",
                "water_max_hours >= 1 AND water_max_hours <= 24 AND water_min_gap_hours >= 0 AND horizon_days BETWEEN 1 AND 365 AND farmer_cancel_hours_before BETWEEN 0 AND 720");
            t.HasCheckConstraint("ck_reservation_settings_machine_open", "machine_max_open_requests BETWEEN 1 AND 50");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.MachineMaxOpenRequests).HasDefaultValue(2);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> b)
    {
        b.ToTable("reservations", t =>
        {
            t.HasCheckConstraint("ck_reservations_range", "end_at > start_at AND requested_end_at > requested_start_at");
            t.HasCheckConstraint("ck_reservations_operator_kind", "operator_user_id IS NULL OR kind = 'Machine'");
            t.HasCheckConstraint("ck_reservations_approved", "status NOT IN ('Approved', 'Completed') OR decided_by_user_id IS NOT NULL");
            t.HasCheckConstraint("ck_reservations_machine_operator", "status <> 'Approved' OR kind <> 'Machine' OR operator_user_id IS NOT NULL");
            t.HasCheckConstraint("ck_reservations_completed", "(status = 'Completed') = (actual_start_at IS NOT NULL AND actual_hours IS NOT NULL AND completed_by_user_id IS NOT NULL AND unit_price IS NOT NULL) OR status = 'NotUsed'");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(12).IsRequired();
        b.Property(x => x.Note).HasMaxLength(300);
        b.Property(x => x.DecisionNote).HasMaxLength(300);
        b.Property(x => x.ExceedReason).HasMaxLength(300);
        b.Property(x => x.CancelReason).HasMaxLength(300);
        b.Property(x => x.NotUsedReason).HasMaxLength(300);
        b.Property(x => x.UnitPrice).HasPrecision(18, 4);
        b.Property(x => x.ExceededHours).HasPrecision(8, 2);
        b.Property(x => x.ExceededGapShortfallHours).HasPrecision(10, 2);
        b.HasOne<ReservationResource>().WithMany().HasForeignKey(x => x.ResourceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ReservationResource>().WithMany().HasForeignKey(x => x.RequestedResourceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OperatorUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OperatorAssignedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ExceededByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CancelledByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CompletedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.NotUsedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ClientId).IsUnique().HasDatabaseName("ux_reservations_client").HasFilter("client_id IS NOT NULL");
        b.HasIndex(x => new { x.ResourceId, x.StartAt });
        b.HasIndex(x => new { x.HouseholdId, x.ResourceId });
        b.HasIndex(x => new { x.Status, x.StartAt });
        b.HasIndex(x => new { x.HouseholdId, x.StartAt });
        // DB seviyesindeki çakışma engelleri (btree_gist + tstzrange '[)' exclusion constraint) migration'da ham SQL ile kurulur:
        //   ex_reservations_resource_range: aynı kaynakta Pending/Approved aralıkları çakışamaz
        //   ex_reservations_operator_range: aynı operatörün Approved aralıkları çakışamaz
    }
}

internal sealed class ReservationCorrectionConfiguration : IEntityTypeConfiguration<ReservationCorrection>
{
    public void Configure(EntityTypeBuilder<ReservationCorrection> b)
    {
        b.ToTable("reservation_corrections");
        b.HasKey(x => x.Id);
        b.Property(x => x.OldStatus).HasConversion<string>().HasMaxLength(12).IsRequired();
        b.Property(x => x.NewStatus).HasConversion<string>().HasMaxLength(12).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
        b.HasOne<Reservation>().WithMany().HasForeignKey(x => x.ReservationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CorrectedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ReservationId, x.Revision }).IsUnique().HasDatabaseName("ux_reservation_corrections_revision");
    }
}
