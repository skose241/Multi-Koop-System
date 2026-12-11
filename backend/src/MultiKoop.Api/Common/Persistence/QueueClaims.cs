using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Common.Persistence;

/// <summary>
/// Veritabanı kuyruğundan iş alma: PostgreSQL <c>FOR UPDATE SKIP LOCKED</c>. Aynı anda çalışan birden çok API örneği aynı satırı
/// ikinci kez ALMAZ (çift işleme/çift SMS yok); satır kilidi, çağıranın transaction'ı bitene kadar tutulur.
/// Not: SALT-OKUNUR sorgu (veri değiştirmez); mimari test bu dosyayı ve yalnızca bu üç sorguyu izin listesine alır.
/// </summary>
public static class QueueClaims
{
    /// <summary>Sıradaki işlenebilir OTP isteği (işlenmemiş, başarısız işaretlenmemiş, bekleme süresi dolmuş); yoksa null. Açık transaction gerekir.</summary>
    public static async Task<OtpRequestJob?> ClaimOtpJob(AppDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        RequireTransaction(db);
        var at = now.UtcDateTime;
        var rows = await db.OtpRequestJobs.FromSql(
            $"SELECT * FROM otp_request_jobs WHERE processed_at IS NULL AND failed_at IS NULL AND (next_attempt_at IS NULL OR next_attempt_at <= {at}) ORDER BY created_at LIMIT 1 FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);
        return rows.FirstOrDefault();
    }

    /// <summary>Sıradaki işlenebilir uyarı SMS'i; yoksa null. Açık transaction gerekir.</summary>
    public static async Task<SmsOutboxItem?> ClaimSmsOutbox(AppDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        RequireTransaction(db);
        var at = now.UtcDateTime;
        var rows = await db.SmsOutbox.FromSql(
            $"SELECT * FROM sms_outbox WHERE processed_at IS NULL AND failed_at IS NULL AND (next_attempt_at IS NULL OR next_attempt_at <= {at}) ORDER BY created_at LIMIT 1 FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);
        return rows.FirstOrDefault();
    }

    /// <summary>Sıradaki push işleri (en çok <paramref name="limit"/>). Açık transaction gerekir.</summary>
    public static async Task<List<PushOutboxItem>> ClaimPushOutbox(AppDbContext db, DateTimeOffset now, int limit, CancellationToken ct)
    {
        RequireTransaction(db);
        var at = now.UtcDateTime;
        return await db.PushOutbox.FromSql(
            $"SELECT * FROM push_outbox WHERE next_attempt_at IS NULL OR next_attempt_at <= {at} ORDER BY created_at LIMIT {limit} FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);
    }

    private static void RequireTransaction(AppDbContext db)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("SKIP LOCKED ile iş alma yalnızca açık bir transaction içinde yapılabilir.");
    }
}
