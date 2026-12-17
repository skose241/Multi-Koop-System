using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Auth.Domain;

namespace MultiKoop.Api.Modules.Notifications;

/// <summary>
/// Push alan telefon. Tanınan cihaza (<see cref="TrustedDevice"/>) bağlıdır: çıkış, PIN değişimi, sorumlu değişimi, çalınma şüphesi gibi
/// cihazı iptal eden HER yol push'u da kendiliğinden keser (gönderimde cihazın geçerliliğine bakılır). Kullanıcı da cihazdan bulunur.
/// </summary>
public sealed class PushDevice
{
    public Guid Id { get; set; }
    public Guid TrustedDeviceId { get; set; }
    /// <summary>Expo push belirteci; bir telefon aynı anda tek kişiye aittir (tekil).</summary>
    [AuditIgnore] public string Token { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Gönderilmeyi bekleyen push: bildirim başına bir satır, bildirimle AYNI transaction'da yazılır; işi bitince silinir.</summary>
public sealed class PushOutboxItem
{
    public Guid NotificationId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>Kaydedilmek üzere olan yeni bildirimler için kuyruk satırı ekler (bildirim üreten modüllerin push'u bilmesi gerekmez).</summary>
    public static void EnqueueNew(AppDbContext db)
    {
        var added = db.ChangeTracker.Entries<Notification>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        if (added.Count == 0) return;
        var queued = db.PushOutbox.Local.Select(x => x.NotificationId).ToHashSet(); // başarısız kayıttan sonra yinelenen SaveChanges
        foreach (var n in added.Where(n => !queued.Contains(n.Id)))
            db.PushOutbox.Add(new PushOutboxItem { NotificationId = n.Id, CreatedAt = n.CreatedAt });
    }
}

/// <summary>Expo'nun kabul ettiği gönderimin takip numarası; sonucu (telefona ulaşmadı, uygulama silinmiş) sonradan sorulur.</summary>
public sealed class PushTicket
{
    public string Id { get; set; } = "";
    public string Token { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class PushDeviceConfiguration : IEntityTypeConfiguration<PushDevice>
{
    public void Configure(EntityTypeBuilder<PushDevice> b)
    {
        b.ToTable("push_devices");
        b.HasKey(x => x.Id);
        b.Property(x => x.Token).HasMaxLength(PushRules.MaxTokenLength).IsRequired();
        b.HasOne<TrustedDevice>().WithMany().HasForeignKey(x => x.TrustedDeviceId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.Token).IsUnique();
        b.HasIndex(x => x.TrustedDeviceId).IsUnique();
    }
}

internal sealed class PushOutboxConfiguration : IEntityTypeConfiguration<PushOutboxItem>
{
    public void Configure(EntityTypeBuilder<PushOutboxItem> b)
    {
        b.ToTable("push_outbox");
        b.HasKey(x => x.NotificationId);
        b.Property(x => x.NotificationId).ValueGeneratedNever();
        b.HasOne<Notification>().WithOne().HasForeignKey<PushOutboxItem>(x => x.NotificationId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.CreatedAt);
    }
}

internal sealed class PushTicketConfiguration : IEntityTypeConfiguration<PushTicket>
{
    public void Configure(EntityTypeBuilder<PushTicket> b)
    {
        b.ToTable("push_tickets");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasMaxLength(100);
        b.Property(x => x.Token).HasMaxLength(PushRules.MaxTokenLength).IsRequired();
        b.HasIndex(x => x.CreatedAt);
    }
}

public static partial class PushRules
{
    public const int MaxTokenLength = 200;

    [GeneratedRegex(@"\A(Exponent|Expo)PushToken\[[A-Za-z0-9_:\-]{1,150}\]\z")]
    private static partial Regex TokenPattern();

    public static bool IsValidToken(string? token) => token is not null && TokenPattern().IsMatch(token);
}

/// <summary>
/// Push metni. Uygulama içi metin (<c>Notification.Body</c>) BİLEREK kullanılmaz: push kilit ekranında görünür ve Expo/Google üzerinden geçer;
/// miktar, tutar, tarih gibi bilgiler yalnızca uygulama içindedir. Tanınmayan tür genel metne düşer (yeni tür eklenince bilgi sızmaz).
/// </summary>
public static class PushText
{
    public static readonly (string Title, string Body) Fallback = ("Multi-Koop", "Yeni bir bildiriminiz var.");

    public static (string Title, string Body) For(string type) => type switch
    {
        NotificationTypes.MilkRecorded => ("Süt kaydı", "Yeni süt kaydınız var."),
        NotificationTypes.MilkCorrected => ("Süt kaydı", "Bir süt kaydınız düzeltildi."),
        NotificationTypes.PriceChanged => ("Fiyatlar", "Bir fiyat güncellendi."),
        NotificationTypes.PriceChangeVoided => ("Fiyatlar", "Bir fiyat değişikliği iptal edildi."),
        NotificationTypes.VetReminder => ("Veteriner", "Yaklaşan bir veteriner kontrolünüz var."),
        NotificationTypes.AdvanceApproved => ("Avans", "Avans talebiniz onaylandı."),
        NotificationTypes.AdvanceRejected => ("Avans", "Avans talebiniz reddedildi."),
        NotificationTypes.AdvanceExpired => ("Avans", "Onaylı avansınızın süresi doldu."),
        NotificationTypes.AdvanceCancelled => ("Avans", "Avans talebiniz iptal edildi."),
        NotificationTypes.ReservationApproved => ("Rezervasyon", "Rezervasyon talebiniz onaylandı."),
        NotificationTypes.ReservationRejected => ("Rezervasyon", "Rezervasyon talebiniz reddedildi."),
        NotificationTypes.ReservationCancelled => ("Rezervasyon", "Rezervasyonunuz iptal edildi."),
        NotificationTypes.ReservationExpired => ("Rezervasyon", "Rezervasyon talebiniz onaylanmadığı için düştü."),
        NotificationTypes.ReservationOperatorAssigned => ("İş ataması", "Size yeni bir iş atandı."),
        NotificationTypes.ReservationOperatorReleased => ("İş ataması", "Bir iş atamanız kaldırıldı."),
        NotificationTypes.UnrecognizedDeviceAttempt or NotificationTypes.PinInvalidated or NotificationTypes.SessionTheftSuspected
            => ("Güvenlik uyarısı", "Hesabınızla ilgili bir uyarı var. Uygulamayı açın."),
        _ => Fallback,
    };
}
