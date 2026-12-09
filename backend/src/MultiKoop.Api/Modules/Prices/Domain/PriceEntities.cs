using MultiKoop.Api.Modules.Ledger.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;

namespace MultiKoop.Api.Modules.Prices.Domain;

/// <summary>Fiyat kalemi: süt (kg), yem/gübre çuvalı, ilaç paketi, su/makine saati... Genel yapı; kalemi muhasebe tanımlar.</summary>
public sealed class PriceItem
{
    public Guid Id { get; set; }
    /// <summary>Kararlı, küçük harfli kod (örn. "milk"); kodda ve modüllerde bu kodla bulunur.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public LedgerUnit Unit { get; set; }
    /// <summary>Hangi modülün fiyatı (<see cref="LedgerSources"/> değerlerinden).</summary>
    public string Module { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Fiyat sürümü: ÜZERİNE YAZILMAZ; yeni fiyat yeni satırdır (<see cref="ValidFrom"/>). Veritabanı UPDATE/DELETE'i reddeder.
/// Bir andaki fiyat = o ana eşit ya da önceki en son <see cref="ValidFrom"/>.
/// </summary>
public sealed class PriceVersion
{
    public Guid Id { get; set; }
    public Guid PriceItemId { get; set; }
    /// <summary>Geçerlilik başlangıcı (UTC an; Türkiye saatiyle gün başı).</summary>
    public DateTimeOffset ValidFrom { get; set; }
    public decimal Price { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedByUserId { get; set; }

    /// <summary>
    /// İptal: henüz yürürlüğe girmemiş bir sürüm silinmez, bu alanlarla işaretlenir (veritabanı tetikleyicisi yalnızca bu alanların ve yalnızca
    /// <c>ValidFrom</c> &gt; şimdi iken değişmesine izin verir). İptal edilen sürüm fiyat sorgularında, grafikte ve çakışma kontrolünde yok sayılır.
    /// </summary>
    public DateTimeOffset? VoidedAt { get; set; }
    public Guid? VoidedByUserId { get; set; }
    public string? VoidReason { get; set; }
}

internal sealed class PriceItemConfiguration : IEntityTypeConfiguration<PriceItem>
{
    public void Configure(EntityTypeBuilder<PriceItem> b)
    {
        b.ToTable("price_items");
        b.HasKey(x => x.Id);
        b.Property(x => x.Code).HasMaxLength(50).IsRequired();
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.Module).HasMaxLength(30).IsRequired();
        b.Property(x => x.Unit).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class PriceVersionConfiguration : IEntityTypeConfiguration<PriceVersion>
{
    public void Configure(EntityTypeBuilder<PriceVersion> b)
    {
        b.ToTable("price_versions", t => t.HasCheckConstraint("ck_price_versions_price", "price >= 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Price).HasPrecision(18, 4);
        b.Property(x => x.Note).HasMaxLength(300);
        b.HasOne<PriceItem>().WithMany().HasForeignKey(x => x.PriceItemId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.VoidReason).HasMaxLength(300);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.VoidedByUserId).OnDelete(DeleteBehavior.Restrict);
        // Aynı gün tek GEÇERLİ sürüm; iptal edilen günün yerine yeni sürüm girilebilir.
        b.HasIndex(x => new { x.PriceItemId, x.ValidFrom }).IsUnique().HasFilter("voided_at IS NULL").HasDatabaseName("ux_price_versions_item_valid_from");
    }
}
