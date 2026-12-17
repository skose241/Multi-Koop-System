namespace MultiKoop.Api.Common;

/// <summary>
/// Gün sınırları Türkiye saatiyle (Europe/Istanbul) belirlenir; veritabanında anlar UTC saklanır.
/// Saat dilimi veritabanı bulunamazsa (nadir, tzdata yok) Türkiye'nin sabit +03:00 ofsetine düşer.
/// </summary>
public static class TurkeyTime
{
    private static readonly TimeZoneInfo Zone = Resolve();

    private static TimeZoneInfo Resolve()
    {
        foreach (var id in new[] { "Europe/Istanbul", "Turkey Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("TR+3", TimeSpan.FromHours(3), "Türkiye", "Türkiye");
    }

    /// <summary>Anın Türkiye saatindeki takvim günü.</summary>
    public static DateOnly ToLocalDate(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>Türkiye saatiyle günün başlangıcı (00:00) — UTC an olarak.</summary>
    public static DateTimeOffset StartOfDay(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>Anın Türkiye saatindeki duvar saati (yarım saat adımı gibi saat denetimleri ve metin biçimleri için).</summary>
    public static DateTime ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone).DateTime;
}
