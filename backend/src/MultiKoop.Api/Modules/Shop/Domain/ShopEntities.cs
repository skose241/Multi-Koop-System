using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Shop.Domain;

/// <summary>
/// Veresiye satış: alışveriş merkezinde hanenin hesabına yazılan fiş TOPLAMI (ürün/barkod detayı mevcut alışveriş uygulamasında kalır).
/// Cari hesaba "Shop" kaynağıyla ModuleCharge (borç) olarak yazılır; kaynak kayıt = <see cref="Id"/>. İptal, silme değil ters kayıttır.
/// </summary>
public sealed class CreditSale
{
    public Guid Id { get; set; }

    /// <summary>İstemcide üretilen UUID (idempotency; tekil).</summary>
    public Guid ClientId { get; set; }

    public Guid HouseholdId { get; set; }
    public decimal Amount { get; set; }

    /// <summary>
    /// Normalleştirilmiş fiş no (kırpılmış, büyük harf). Yeni kayıtlarda zorunlu; null yalnızca zorunluluktan önceki kayıtlarda olur.
    /// Aynı hanede, aynı satış yılında iptal edilmemiş iki kayıtta tekrar edemez (numara gün+ay içerir, yıl içermez: 1712-01).
    /// </summary>
    public string? ReceiptNo { get; set; }

    /// <summary>Satış yılı (DB'de <see cref="SaleDate"/>'ten hesaplanır); yalnızca fiş no tekilliği için.</summary>
    public int SaleYear { get; private set; }
    public string? Description { get; set; }

    /// <summary>Alışverişin yapıldığı gün (Türkiye günü). Bugün ya da en çok <c>Shop:MaxBackdateDays</c> gün öncesi.</summary>
    public DateOnly SaleDate { get; set; }

    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>Cari defterdeki borç kaydı (FK yok: defter yalnızca eklenir ve test/bakım temizlikleri tabloyu bağımsız yönetir).</summary>
    public Guid LedgerEntryId { get; set; }

    /// <summary>İptalin ters kaydı (muhasebe ters kaydı cari ekranından yaptıysa o kayıt).</summary>
    public Guid? ReversalEntryId { get; set; }

    public bool IsCancelled => CancelledAt is not null;
}

internal sealed class CreditSaleConfiguration : IEntityTypeConfiguration<CreditSale>
{
    public void Configure(EntityTypeBuilder<CreditSale> b)
    {
        b.ToTable("credit_sales", t =>
        {
            t.HasCheckConstraint("ck_credit_sales_amount", "amount > 0");
            t.HasCheckConstraint("ck_credit_sales_cancel", "(cancelled_at IS NULL) = (cancelled_by_user_id IS NULL)");
        });
        b.HasKey(x => x.Id);
        b.Ignore(x => x.IsCancelled);
        b.Property(x => x.ReceiptNo).HasMaxLength(50);
        b.Property(x => x.SaleYear).HasComputedColumnSql("(EXTRACT(YEAR FROM sale_date))::int", stored: true);
        b.Property(x => x.Description).HasMaxLength(300);
        b.Property(x => x.CancelReason).HasMaxLength(300);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CancelledByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ClientId).IsUnique().HasDatabaseName("ux_credit_sales_client");
        // Aynı hanede aynı yıl içinde aynı fiş no ile iptal edilmemiş ikinci kayıt olmaz (çift giriş engeli; son savunma).
        b.HasIndex(x => new { x.HouseholdId, x.ReceiptNo, x.SaleYear }).IsUnique().HasDatabaseName("ux_credit_sales_receipt")
            .HasFilter("receipt_no IS NOT NULL AND cancelled_at IS NULL");
        b.HasIndex(x => new { x.SaleDate, x.CreatedAt });
        b.HasIndex(x => new { x.HouseholdId, x.SaleDate });
        b.HasIndex(x => new { x.CreatedByUserId, x.CreatedAt });
    }
}
