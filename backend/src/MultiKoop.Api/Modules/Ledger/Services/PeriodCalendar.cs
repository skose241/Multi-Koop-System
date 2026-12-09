namespace MultiKoop.Api.Modules.Ledger.Services;

/// <summary>
/// Saf (veritabanından bağımsız) dönem takvimi. Dönem, ayın <c>startDay</c>'inde başlar, ertesi ayın <c>startDay - 1</c>'inde biter
/// (ör. 15 -> 15 Ocak - 14 Şubat). Başlangıç günü 1-28 aralığındadır (her ayda vardır).
/// </summary>
public static class PeriodCalendar
{
    public const int MinStartDay = 1;
    public const int MaxStartDay = 28;

    public static bool IsValidStartDay(int day) => day is >= MinStartDay and <= MaxStartDay;

    /// <summary>Verilen günü içeren dönem: başlangıç, <paramref name="date"/>'e eşit ya da ondan önceki en yakın başlangıç günüdür.</summary>
    public static (DateOnly Start, DateOnly End) Containing(DateOnly date, int startDay)
    {
        Validate(startDay);
        var start = date.Day >= startDay
            ? new DateOnly(date.Year, date.Month, startDay)
            : new DateOnly(date.Year, date.Month, startDay).AddMonths(-1);
        return (start, NextStartAfter(start, startDay).AddDays(-1));
    }

    /// <summary>
    /// Bir önceki dönemin bitişinden hemen sonra başlayan dönem. Ayar değişmişse geçiş dönemi kısa/uzun olabilir:
    /// başlangıç hep önceki bitişin ertesi günüdür, bitiş yeni ayara göre bir sonraki başlangıç gününden önceki gündür.
    /// </summary>
    public static (DateOnly Start, DateOnly End) After(DateOnly previousEnd, int startDay)
    {
        Validate(startDay);
        var start = previousEnd.AddDays(1);
        return (start, NextStartAfter(start, startDay).AddDays(-1));
    }

    /// <summary><paramref name="date"/>'ten KESİNLİKLE sonraki ilk başlangıç günü.</summary>
    public static DateOnly NextStartAfter(DateOnly date, int startDay)
    {
        var candidate = new DateOnly(date.Year, date.Month, startDay);
        return candidate > date ? candidate : candidate.AddMonths(1);
    }

    private static void Validate(int startDay)
    {
        if (!IsValidStartDay(startDay)) throw new ArgumentOutOfRangeException(nameof(startDay), "Dönem başlangıç günü 1-28 olmalıdır.");
    }
}
