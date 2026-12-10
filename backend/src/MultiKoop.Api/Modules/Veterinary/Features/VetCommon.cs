using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Veterinary.Domain;
using MultiKoop.Api.Modules.Veterinary.Services;

namespace MultiKoop.Api.Modules.Veterinary.Features;

public enum VetPartyKind { Household, Customer }

/// <summary>
/// İşlemin/ödemenin müşterisi. Üye dışı müşterinin adı ve telefonu yalnızca onu kaydeden veterinere döner; telefon listelerde maskelidir
/// (<see cref="Phone"/>), tam telefon yalnızca ayrıntıda (<see cref="PhoneIsMasked"/> = false).
/// </summary>
public sealed record VetPartyDto(
    VetPartyKind Kind, Guid? HouseholdId, Guid? CustomerId, string? MemberNo, string Name, string? Phone, bool PhoneIsMasked, bool IsActive);

public sealed record VetLineDto(Guid Id, VetItemKind Kind, Guid? PriceItemId, string Name, VetUnit Unit, decimal Quantity, decimal UnitPrice, decimal Amount);

public sealed record VetAnimalRefDto(Guid Id, string EarTag);

/// <param name="PaidAmount">İptal edilmemiş ödeme dağıtımlarının toplamı.</param>
/// <param name="Outstanding">Kalan borç (iptal edilmiş işlemde 0).</param>
public sealed record VetRecordSummaryDto(
    Guid Id, DateTimeOffset PerformedAt, VetPartyDto Customer, string Description, decimal ServiceTotal, decimal MedicineTotal, decimal Total,
    decimal PaidAmount, decimal Outstanding, VetPaymentStatus PaymentStatus, VetRecordStatus Status, DateOnly? NextCheckDate, VetCheckKind? NextCheckKind,
    IReadOnlyList<string> AnimalTags, int Revision);

public sealed record VetRevisionDto(
    int Revision, DateTimeOffset ChangedAt, decimal OldTotal, decimal NewTotal, string Reason, string ChangedByName, JsonElement OldContent, JsonElement NewContent);

public sealed record VetRecordPaymentRefDto(Guid PaymentId, DateTimeOffset PaidAt, VetPaymentMethod Method, decimal Amount, bool IsCancelled);

/// <summary>Veterinerin gördüğü ayrıntı: iç not, kalemler, hayvanlar, düzeltme geçmişi ve bu işleme dağıtılmış ödemeler.</summary>
public sealed record VetRecordDetailDto(
    VetRecordSummaryDto Summary, string? InternalNote, IReadOnlyList<VetLineDto> Lines, IReadOnlyList<VetAnimalRefDto> Animals,
    IReadOnlyList<VetRevisionDto> Revisions, IReadOnlyList<VetRecordPaymentRefDto> Payments, DateTimeOffset? CancelledAt, string? CancelReason);

public sealed record VetRecordResultDto(VetRecordDetailDto Record, bool AlreadyExisted);

/// <summary>Düzeltme geçmişinde saklanan içerik görüntüsü (JSON).</summary>
internal sealed record VetSnapshot(
    DateTimeOffset PerformedAt, string Description, string? InternalNote, DateOnly? NextCheckDate, VetCheckKind? NextCheckKind,
    IReadOnlyList<Guid> AnimalIds, IReadOnlyList<VetSnapshotLine> Lines, decimal ServiceTotal, decimal MedicineTotal, decimal Total);

internal sealed record VetSnapshotLine(VetItemKind Kind, string Name, VetUnit Unit, decimal Quantity, decimal UnitPrice, decimal Amount);

internal static class VetJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Sondaki sıfırları atar (1.000 ile 1 aynı JSON olur): değişiklik karşılaştırması gereksiz düzeltme kaydı üretmesin.</summary>
    /// <summary>UTC + mikrosaniye (PostgreSQL hassasiyeti): saklanan ile istemciden gelen aynı an eşit sayılır.</summary>
    private static DateTimeOffset Micros(DateTimeOffset t) { var u = t.ToUniversalTime(); return new DateTimeOffset(u.UtcTicks - u.UtcTicks % 10, TimeSpan.Zero); }

    private static decimal N(decimal d) => d / 1.0000000000000000000000000000m;

    public static string Serialize(VetSnapshot s) => JsonSerializer.Serialize(s with
    {
        PerformedAt = Micros(s.PerformedAt), ServiceTotal = N(s.ServiceTotal), MedicineTotal = N(s.MedicineTotal), Total = N(s.Total),
        Lines = s.Lines.Select(l => l with { Quantity = N(l.Quantity), UnitPrice = N(l.UnitPrice), Amount = N(l.Amount) }).ToList(),
    }, Options);

    public static JsonElement ToElement(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    public static VetSnapshot Snapshot(VetRecord r, IEnumerable<VetRecordLine> lines, IEnumerable<Guid> animalIds) =>
        new(r.PerformedAt.ToUniversalTime(), r.Description, r.InternalNote, r.NextCheckDate, r.NextCheckKind, animalIds.Order().ToList(),
            lines.OrderBy(l => l.SortOrder).Select(l => new VetSnapshotLine(l.Kind, l.Name, l.Unit, l.Quantity, l.UnitPrice, l.Amount)).ToList(),
            r.ServiceTotal, r.MedicineTotal, r.Total);
}

/// <summary>Müşteri adlarını toplu çözer; üye dışı müşteriler yalnızca çağıran veterinerinkilerle sınırlıdır.</summary>
internal sealed class VetPartyResolver
{
    private readonly Dictionary<Guid, (string MemberNo, string Name)> _households;
    private readonly Dictionary<Guid, (string Name, string Phone, bool Active)> _customers;

    private VetPartyResolver(Dictionary<Guid, (string, string)> h, Dictionary<Guid, (string, string, bool)> c) { _households = h; _customers = c; }

    public static async Task<VetPartyResolver> Load(AppDbContext db, Guid me, IEnumerable<Guid?> householdIds, IEnumerable<Guid?> customerIds, CancellationToken ct)
    {
        var hIds = householdIds.Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
        var cIds = customerIds.Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
        var households = new Dictionary<Guid, (string, string)>();
        if (hIds.Count > 0)
            foreach (var h in await db.Households.AsNoTracking().Where(h => hIds.Contains(h.Id)).Select(h => new { h.Id, h.MemberNo, h.DisplayName }).ToListAsync(ct)) households[h.Id] = (h.MemberNo, h.DisplayName);
        var customers = new Dictionary<Guid, (string, string, bool)>();
        if (cIds.Count > 0)
            foreach (var c in await db.VetCustomers.AsNoTracking().Where(c => cIds.Contains(c.Id) && c.VetUserId == me).Select(c => new { c.Id, c.Name, c.Phone, c.IsActive }).ToListAsync(ct)) customers[c.Id] = (c.Name, c.Phone, c.IsActive);
        return new VetPartyResolver(households, customers);
    }

    /// <summary>Müşteri çağıran veterinerin mi (başkasının müşterisi çözülmez).</summary>
    public bool OwnsCustomer(Guid customerId) => _customers.ContainsKey(customerId);

    public VetPartyDto Party(Guid? householdId, Guid? customerId, bool revealPhone)
    {
        if (householdId is { } h)
        {
            _households.TryGetValue(h, out var v);
            return new VetPartyDto(VetPartyKind.Household, h, null, v.MemberNo, v.Name ?? "", null, false, true);
        }
        _customers.TryGetValue(customerId!.Value, out var c);
        // Müşteri çağıran veterinerin değilse (olmamalı) ad/telefon döndürülmez.
        var phone = c.Phone is null ? null : revealPhone ? c.Phone : VetAccess.MaskPhone(c.Phone);
        return new VetPartyDto(VetPartyKind.Customer, null, customerId, null, c.Name ?? "Üye dışı müşteri", phone, !revealPhone, c.Active);
    }
}

/// <summary>
/// İdempotency için kanonik istek özeti (SHA-256, hex). Aynı <c>requestId</c> yalnızca BİREBİR aynı içerikle tekrarlanabilir; içerik farklıysa 409
/// (<c>client_id_conflict</c>). Zaman UTC'ye normalize edilir; kalemler girildiği sırayla, hayvanlar/dağıtımlar sıralı alınır.
/// </summary>
internal static class VetRequestHash
{
    private static string D(decimal v) => v.ToString("0.####################", global::System.Globalization.CultureInfo.InvariantCulture);
    private static string T(DateTimeOffset? v) => v is null ? "-" : v.Value.UtcTicks.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
    private static string S(string? v) => string.IsNullOrWhiteSpace(v) ? "" : v.Trim();

    public static string ForRecord(CreateVetRecordCommand c)
    {
        var sb = new global::System.Text.StringBuilder("record|");
        sb.Append(c.HouseholdId).Append('|').Append(c.CustomerId).Append('|').Append(T(c.PerformedAt)).Append('|').Append(S(c.Description)).Append('|').Append(S(c.InternalNote)).Append('|')
          .Append(c.NextCheckDate?.ToString("yyyy-MM-dd")).Append('|').Append(c.NextCheckDate is null ? "" : (c.NextCheckKind ?? VetCheckKind.Checkup).ToString()).Append('|');
        foreach (var a in (c.AnimalIds ?? []).Order()) sb.Append(a).Append(',');
        sb.Append('|');
        foreach (var l in c.Lines)
            sb.Append(l.LineId).Append(':').Append(l.PriceItemId).Append(':').Append(l.Kind).Append(':').Append(S(l.Name)).Append(':').Append(l.Unit).Append(':')
              .Append(D(l.Quantity)).Append(':').Append(l.UnitPrice is { } p ? D(p) : "-").Append(';');
        return Hash(sb.ToString());
    }

    public static string ForPayment(RecordVetPaymentCommand c)
    {
        var sb = new global::System.Text.StringBuilder("payment|");
        sb.Append(c.HouseholdId).Append('|').Append(c.CustomerId).Append('|').Append(D(c.Amount)).Append('|').Append(c.Method).Append('|').Append(T(c.PaidAt)).Append('|').Append(S(c.Note)).Append('|');
        foreach (var a in (c.Allocations ?? []).OrderBy(a => a.RecordId)) sb.Append(a.RecordId).Append(':').Append(D(a.Amount)).Append(';');
        return Hash(sb.ToString());
    }

    private static string Hash(string s) => Convert.ToHexString(global::System.Security.Cryptography.SHA256.HashData(global::System.Text.Encoding.UTF8.GetBytes(s)));
}
