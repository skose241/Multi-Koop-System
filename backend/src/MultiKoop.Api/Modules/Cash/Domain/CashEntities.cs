using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Advance.Domain;

namespace MultiKoop.Api.Modules.Cash.Domain;

public enum CashDayStatus { Open, Closed }

/// <summary>Hareket türü: avans ödemesi ve ödemenin geri alınması (giriş) sistem tarafından, elle giriş/çıkış kasiyer tarafından (açıklama zorunlu).</summary>
public enum CashMovementType { AdvancePayout, ManualIn, ManualOut, AdvanceReversal }

public enum CashDirection { In, Out }

/// <summary>
/// Kasa günü: yalnızca BU SİSTEMİN nakdi (alışveriş merkezinin peşin satışları mevcut uygulamada kalır). Tek fiziksel kasa: aynı anda tek açık gün
/// (DB'de kısmi tekil indeks). Kapanışta sayılan tutar ile beklenen (açılış + girişler - çıkışlar) farkı kaydedilir; kapanan gün değiştirilemez.
/// </summary>
public sealed class CashDay
{
    public Guid Id { get; set; }

    /// <summary>Günün açıldığı Türkiye takvim günü.</summary>
    public DateOnly BusinessDate { get; set; }
    public CashDayStatus Status { get; set; }

    public decimal OpeningAmount { get; set; }
    public string? OpeningNote { get; set; }
    public Guid OpenedByUserId { get; set; }
    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>Açılışta önceki kapanışın sayılan tutarı (ilk gün null) ve açılış tutarının ondan farkı (açılış - önceki sayım); engel değil, raporda görünür.</summary>
    public decimal? PreviousClosingAmount { get; set; }
    public decimal? OpeningDifference { get; set; }

    public decimal? ExpectedAmount { get; set; }
    public decimal? CountedAmount { get; set; }

    /// <summary>Sayılan - beklenen (negatif: eksik, pozitif: fazla).</summary>
    public decimal? Difference { get; set; }
    public string? ClosingNote { get; set; }
    public Guid? ClosedByUserId { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

/// <summary>Kasa hareketi. YALNIZCA EKLENİR (tetikleyici UPDATE/DELETE reddeder); yanlış elle giriş, ters yönlü yeni hareketle düzeltilir.</summary>
public sealed class CashMovement
{
    public Guid Id { get; set; }

    /// <summary>İstemci UUID'si (elle hareketlerde idempotency; avans ödemesinde null).</summary>
    public Guid? ClientId { get; set; }

    public Guid CashDayId { get; set; }
    public CashMovementType Type { get; set; }
    public CashDirection Direction { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }

    /// <summary>Avans ödemesinde ilgili avans (bir avans için en çok bir hareket: tekil).</summary>
    public Guid? AdvanceRequestId { get; set; }

    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public decimal SignedAmount => Direction == CashDirection.In ? Amount : -Amount;
}

internal sealed class CashDayConfiguration : IEntityTypeConfiguration<CashDay>
{
    public void Configure(EntityTypeBuilder<CashDay> b)
    {
        b.ToTable("cash_days", t =>
        {
            t.HasCheckConstraint("ck_cash_days_opening", "opening_amount >= 0");
            t.HasCheckConstraint("ck_cash_days_counted", "counted_amount IS NULL OR counted_amount >= 0");
            t.HasCheckConstraint("ck_cash_days_closed", "(status = 'Closed') = (closed_at IS NOT NULL AND counted_amount IS NOT NULL AND expected_amount IS NOT NULL AND difference IS NOT NULL AND closed_by_user_id IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.OpeningNote).HasMaxLength(300);
        b.Property(x => x.ClosingNote).HasMaxLength(300);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OpenedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);
        // Tek fiziksel kasa: aynı anda en çok bir AÇIK gün (açık satırlarda status sabit olduğundan en çok bir satır).
        b.HasIndex(x => x.Status).IsUnique().HasDatabaseName("ux_cash_days_open").HasFilter("status = 'Open'");
        b.HasIndex(x => new { x.BusinessDate, x.OpenedAt });
    }
}

internal sealed class CashMovementConfiguration : IEntityTypeConfiguration<CashMovement>
{
    public void Configure(EntityTypeBuilder<CashMovement> b)
    {
        b.ToTable("cash_movements", t =>
        {
            t.HasCheckConstraint("ck_cash_movements_amount", "amount > 0");
            t.HasCheckConstraint("ck_cash_movements_type", "(type = 'ManualIn' AND direction = 'In' AND advance_request_id IS NULL AND description IS NOT NULL)"
                + " OR (type = 'ManualOut' AND direction = 'Out' AND advance_request_id IS NULL AND description IS NOT NULL)"
                + " OR (type = 'AdvancePayout' AND direction = 'Out' AND advance_request_id IS NOT NULL)"
                + " OR (type = 'AdvanceReversal' AND direction = 'In' AND advance_request_id IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Ignore(x => x.SignedAmount);
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(x => x.Direction).HasConversion<string>().HasMaxLength(5).IsRequired();
        b.Property(x => x.Description).HasMaxLength(300);
        b.HasOne<CashDay>().WithMany().HasForeignKey(x => x.CashDayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AdvanceRequest>().WithMany().HasForeignKey(x => x.AdvanceRequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        // Bir avans için en çok bir ödeme hareketi (çift ödemenin son savunması); elle hareketlerde istemci UUID'si tekil.
        b.HasIndex(x => new { x.AdvanceRequestId, x.Type }).IsUnique().HasDatabaseName("ux_cash_movements_advance").HasFilter("advance_request_id IS NOT NULL");
        b.HasIndex(x => x.ClientId).IsUnique().HasDatabaseName("ux_cash_movements_client").HasFilter("client_id IS NOT NULL");
        b.HasIndex(x => new { x.CashDayId, x.CreatedAt });
    }
}
