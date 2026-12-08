using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.Api.Modules.Ledger.Services;

public interface IPeriodService
{
    /// <summary>Geçerli dönem başlangıç günü: kooperatif ayarı, yoksa yapılandırmadaki varsayılan.</summary>
    Task<int> GetStartDay(CancellationToken ct);

    /// <summary>Günü kapsayan dönem; yoksa (kilit altında, ardışık) oluşturur. Açık transaction gerekir.</summary>
    Task<SettlementPeriod> EnsureForDate(DateOnly date, CancellationToken ct);

    /// <summary>Salt okunur: günü kapsayan dönem ya da null.</summary>
    Task<SettlementPeriod?> FindForDate(DateOnly date, CancellationToken ct);
}

/// <summary>
/// Dönemler tembel ve ardışık oluşturulur: her dönemin sınırı oluşturulduğu andaki ayara göre SABİTLENİR; sonraki ayar değişikliği
/// yalnızca henüz oluşturulmamış (gelecek) dönemleri etkiler. Zaman: Türkiye gün sınırları.
/// </summary>
internal sealed class PeriodService(AppDbContext db, IOptions<SettlementOptions> options, TimeProvider time) : IPeriodService
{
    private const int MaxPeriodsPerCall = 36;

    public async Task<int> GetStartDay(CancellationToken ct)
    {
        var stored = await db.PeriodSettings.AsNoTracking().Select(s => (int?)s.StartDay).FirstOrDefaultAsync(ct);
        var day = stored ?? options.Value.DefaultPeriodStartDay;
        return PeriodCalendar.IsValidStartDay(day) ? day : 1;
    }

    public Task<SettlementPeriod?> FindForDate(DateOnly date, CancellationToken ct) =>
        db.SettlementPeriods.FirstOrDefaultAsync(p => p.StartDate <= date && p.EndDate >= date, ct);

    public async Task<SettlementPeriod> EnsureForDate(DateOnly date, CancellationToken ct)
    {
        var found = await FindForDate(date, ct);
        if (found is not null) return found;

        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Dönem oluşturma açık bir transaction gerektirir.");
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.PeriodCreation, ct);
        found = await FindForDate(date, ct); // kilidi beklerken başkası oluşturmuş olabilir
        if (found is not null) return found;

        var startDay = await GetStartDay(ct);
        var now = time.GetUtcNow();
        var last = await db.SettlementPeriods.OrderByDescending(p => p.EndDate).FirstOrDefaultAsync(ct);
        SettlementPeriod? result = null;

        if (last is null)
        {
            var (s, e) = PeriodCalendar.Containing(date, startDay);
            result = NewPeriod(s, e, now);
        }
        else
        {
            var first = await db.SettlementPeriods.MinAsync(p => p.StartDate, ct);
            if (date < first)
                throw new ApiException(ApiErrorCodes.BadRequest, "Bu tarih ilk hakediş döneminden önce; kayıt girilemez.");
            var created = 0;
            var cursor = last;
            while (cursor.EndDate < date)
            {
                if (++created > MaxPeriodsPerCall)
                    throw new ApiException(ApiErrorCodes.BadRequest, "Tarih, son dönemden çok ileride; kayıt girilemez.");
                var (s, e) = PeriodCalendar.After(cursor.EndDate, startDay);
                cursor = NewPeriod(s, e, now);
                if (cursor.EndDate >= date) result = cursor;
            }
        }
        await db.SaveChangesAsync(ct);
        return result ?? throw new InvalidOperationException("Dönem oluşturulamadı.");
    }

    private SettlementPeriod NewPeriod(DateOnly start, DateOnly end, DateTimeOffset now)
    {
        var p = new SettlementPeriod { Id = Guid.CreateVersion7(), StartDate = start, EndDate = end, Status = PeriodStatus.Open, CreatedAt = now };
        db.SettlementPeriods.Add(p);
        return p;
    }
}
