using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Advance.Domain;

/// <summary>
/// Avans durumu. Requested -> Approved | Rejected | Cancelled; Approved -> Paid | Cancelled | Expired. Paid, Rejected, Cancelled ve Expired son durumlardır
/// (ödenen avans iptal edilemez; yalnızca ayrı "ödemeyi geri al" işlemiyle Reversed olur). Cari hesaba yalnızca Paid'e geçişte yazılır.
/// </summary>
public enum AdvanceStatus { Requested, Approved, Rejected, Paid, Cancelled, Expired, Reversed }

/// <summary>
/// Avans talebi: talep -> onay -> kasiyer ödemesi ayrı durumlardır. Tutara sınır yoktur; onaylayan hanenin güncel bakiyesini ve dönemin süt
/// alacağını görerek karar verir. Ödeme aynı transaction'da kasa çıkış hareketi + cari hesap kaydı (Payout, Cash, kaynak "Advance") üretir.
/// </summary>
public sealed class AdvanceRequest
{
    public Guid Id { get; set; }

    /// <summary>İstemci UUID'si (isteğe bağlı; mobil yeniden deneme için idempotency).</summary>
    public Guid? ClientId { get; set; }

    public Guid HouseholdId { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
    public AdvanceStatus Status { get; set; }

    /// <summary>Talebi açan kullanıcı (çiftçinin kendisi ya da onun adına işlem yapan personel).</summary>
    public Guid RequestedByUserId { get; set; }
    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>Onaylayan / reddeden kullanıcı.</summary>
    public Guid? DecidedByUserId { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>Red gerekçesi (red için zorunlu) ya da onay notu.</summary>
    public string? DecisionNote { get; set; }

    /// <summary>Onaylayan, talebi açan kişiyse ya da talep onaylayanın kendi hanesine aitse true ("kendi talebini onayladı").</summary>
    public bool SelfApproved { get; set; }

    /// <summary>Onay anında sabitlenen son ödeme anı (sonradan ayar değişse de değişmez). Bu andan itibaren ödenemez; işçi Expired yapar.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? ExpiredAt { get; set; }

    public Guid? CancelledByUserId { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }

    public Guid? PaidByUserId { get; set; }
    public DateTimeOffset? PaidAt { get; set; }

    /// <summary>Ödeme isteğinin istemci UUID'si (aynı kasiyerin aynı isteği tekrarı idempotent sonuç döner).</summary>
    public Guid? PayClientId { get; set; }

    /// <summary>Ödemenin geri alınması (ters cari kayıt + kasaya giriş); gerekçe zorunlu.</summary>
    public Guid? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
    public string? ReverseReason { get; set; }
    public Guid? ReversalEntryId { get; set; }

    /// <summary>Ödemenin cari defter kaydı (FK yok; defter yalnızca eklenir).</summary>
    public Guid? LedgerEntryId { get; set; }

    public static bool IsOpen(AdvanceStatus s) => s is AdvanceStatus.Requested or AdvanceStatus.Approved;
}

/// <summary>Tek satırlık (Id=1) kooperatif ayarı: onaylanmış avansın ödeme için geçerlilik süresi (gün). Yalnızca yeni onayları etkiler.</summary>
public sealed class AdvanceSettings
{
    public const int SingletonId = 1;
    public int Id { get; set; } = SingletonId;
    public int ExpiryDays { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

internal sealed class AdvanceRequestConfiguration : IEntityTypeConfiguration<AdvanceRequest>
{
    public void Configure(EntityTypeBuilder<AdvanceRequest> b)
    {
        b.ToTable("advance_requests", t =>
        {
            t.HasCheckConstraint("ck_advance_requests_amount", "amount > 0");
            t.HasCheckConstraint("ck_advance_requests_approved", "status NOT IN ('Approved', 'Paid', 'Reversed') OR (expires_at IS NOT NULL AND decided_by_user_id IS NOT NULL)");
            t.HasCheckConstraint("ck_advance_requests_paid", "(status IN ('Paid', 'Reversed')) = (paid_at IS NOT NULL AND ledger_entry_id IS NOT NULL)");
            t.HasCheckConstraint("ck_advance_requests_reversed", "(status = 'Reversed') = (reversed_at IS NOT NULL AND reversal_entry_id IS NOT NULL AND reversed_by_user_id IS NOT NULL AND reverse_reason IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(12).IsRequired();
        b.Property(x => x.Note).HasMaxLength(300);
        b.Property(x => x.DecisionNote).HasMaxLength(300);
        b.Property(x => x.CancelReason).HasMaxLength(300);
        b.Property(x => x.ReverseReason).HasMaxLength(300);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CancelledByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.PaidByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReversedByUserId).OnDelete(DeleteBehavior.Restrict);
        // Bir hanenin aynı anda tek açık (Requested/Approved) talebi olur.
        b.HasIndex(x => x.HouseholdId).IsUnique().HasDatabaseName("ux_advance_requests_open")
            .HasFilter("status IN ('Requested', 'Approved')");
        b.HasIndex(x => x.ClientId).IsUnique().HasDatabaseName("ux_advance_requests_client").HasFilter("client_id IS NOT NULL");
        b.HasIndex(x => new { x.Status, x.ExpiresAt });
        b.HasIndex(x => new { x.HouseholdId, x.RequestedAt });
        b.HasIndex(x => x.RequestedAt);
    }
}

internal sealed class AdvanceSettingsConfiguration : IEntityTypeConfiguration<AdvanceSettings>
{
    public void Configure(EntityTypeBuilder<AdvanceSettings> b)
    {
        b.ToTable("advance_settings", t => t.HasCheckConstraint("ck_advance_settings_days", "expiry_days BETWEEN 1 AND 60"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
