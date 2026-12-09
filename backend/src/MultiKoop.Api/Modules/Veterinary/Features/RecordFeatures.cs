using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Veterinary.Domain;
using MultiKoop.Api.Modules.Veterinary.Services;

namespace MultiKoop.Api.Modules.Veterinary.Features;

/// <summary>
/// İşlem kalemi girişi. Üç biçim: (1) <c>PriceItemId</c>: fiyat listesinden (fiyat verilmezse şu anki fiyat snapshot alınır);
/// (2) serbest kalem: <c>Kind</c> + <c>Name</c> + <c>Unit</c> + <c>UnitPrice</c>; (3) düzeltmede <c>LineId</c>: mevcut kalem (ad/birim/fiyat korunur;
/// yalnızca miktar ve isteğe bağlı fiyat değişir; böylece eski işlemin fiyat snapshot'ı kendiliğinden değişmez).
/// </summary>
public sealed record VetLineInput(Guid? LineId, Guid? PriceItemId, VetItemKind? Kind, string? Name, VetUnit? Unit, decimal Quantity, decimal? UnitPrice);

internal static class VetLineBuilder
{
    /// <summary>Kalemleri çözer ve tutarları hesaplar (satır bazında kuruşa yuvarlama: <see cref="VetCalculator.LineAmount"/>).</summary>
    public static async Task<List<VetRecordLine>> Build(
        AppDbContext db, Guid me, IReadOnlyList<VetLineInput> inputs, IReadOnlyDictionary<Guid, VetRecordLine> existing, DateTimeOffset now, CancellationToken ct)
    {
        var itemIds = inputs.Where(i => i.LineId is null && i.PriceItemId is not null).Select(i => i.PriceItemId!.Value).Distinct().ToList();
        var items = itemIds.Count == 0 ? new Dictionary<Guid, VetPriceItem>()
            : await db.VetPriceItems.AsNoTracking().Where(i => itemIds.Contains(i.Id) && i.VetUserId == me).ToDictionaryAsync(i => i.Id, ct);
        var prices = await VetPriceMapper.CurrentPrices(db, itemIds, now, ct);
        var usedLineIds = new HashSet<Guid>();
        var result = new List<VetRecordLine>();
        for (var idx = 0; idx < inputs.Count; idx++)
        {
            var input = inputs[idx];
            var line = new VetRecordLine { Id = Guid.CreateVersion7(), SortOrder = idx + 1, Quantity = input.Quantity };
            if (input.LineId is { } lineId)
            {
                if (!existing.TryGetValue(lineId, out var old) || !usedLineIds.Add(lineId))
                    throw new ApiException(ApiErrorCodes.BadRequest, "Düzeltilen kalem bu işlemde bulunamadı ya da iki kez verildi.");
                line.Kind = old.Kind; line.PriceItemId = old.PriceItemId; line.Name = old.Name; line.Unit = old.Unit; line.UnitPrice = input.UnitPrice ?? old.UnitPrice;
            }
            else if (input.PriceItemId is { } itemId)
            {
                if (!items.TryGetValue(itemId, out var item)) throw VetAccess.NotFound("Fiyat kalemi");
                if (!item.IsActive) throw new ApiException(ApiErrorCodes.Conflict, $"'{item.Name}' kalemi pasif; işlemde kullanılamaz.", StatusCodes.Status409Conflict);
                decimal price;
                if (input.UnitPrice is { } given) price = given;
                else if (prices.TryGetValue(itemId, out var p)) price = p.Price;
                else throw new ApiException(ApiErrorCodes.Conflict, $"'{item.Name}' kalemi için fiyat tanımlı değil.", StatusCodes.Status409Conflict);
                line.Kind = item.Kind; line.PriceItemId = item.Id; line.Name = item.Name; line.Unit = item.Unit; line.UnitPrice = price;
            }
            else
            {
                line.Kind = input.Kind!.Value; line.Name = input.Name!.Trim(); line.Unit = input.Unit!.Value; line.UnitPrice = input.UnitPrice!.Value;
            }
            line.Amount = VetCalculator.LineAmount(line.Quantity, line.UnitPrice);
            if (line.Amount > VetLimits.MaxLineAmount)
                throw new ApiException(ApiErrorCodes.BadRequest, $"Kalem tutarı en fazla {VetLimits.MaxLineAmount:N0} olabilir.");
            result.Add(line);
        }
        return result;
    }
}

internal static class VetRecordRules
{
    public static void Lines<T>(AbstractValidator<T> v, Func<T, IReadOnlyList<VetLineInput>?> lines)
    {
        v.RuleFor(x => lines(x)).NotNull().Must(l => l is { Count: > 0 }).WithMessage("En az bir kalem gerekli.")
            .Must(l => l is null || l.Count <= VetLimits.MaxLines).WithMessage($"Bir işlemde en fazla {VetLimits.MaxLines} kalem olabilir.")
            .Must(l => l is null || l.All(i => i is not null)).WithMessage("Kalem listesinde boş öğe olamaz.")
            .OverridePropertyName("lines");
        v.RuleForEach(x => lines(x)).SetValidator(new VetLineInputValidator()).OverridePropertyName("lines");
    }

    public static IRuleBuilderOptions<T, string> Text<T>(IRuleBuilder<T, string> rule, int max) => rule.NotEmpty().MaximumLength(max);
}

internal sealed class VetLineInputValidator : AbstractValidator<VetLineInput>
{
    public VetLineInputValidator()
    {
        RuleFor(x => x.Quantity).GreaterThan(0m).LessThanOrEqualTo(VetLimits.MaxQuantity)
            .Must(q => VetCalculator.HasAtMostDecimals(q, VetLimits.QuantityDecimals)).WithMessage($"Miktar en fazla {VetLimits.QuantityDecimals} ondalık basamaklı olabilir.");
        RuleFor(x => x.UnitPrice).Must(p => p is null || (p >= 0m && p <= VetLimits.MaxUnitPrice && VetCalculator.HasAtMostDecimals(p.Value, VetLimits.UnitPriceDecimals)))
            .WithMessage($"Birim fiyat 0 ile {VetLimits.MaxUnitPrice:N0} arasında, en fazla {VetLimits.UnitPriceDecimals} ondalıklı olmalı.");
        When(x => x.LineId is null && x.PriceItemId is null, () =>
        {
            RuleFor(x => x.Kind).NotNull().IsInEnum().WithMessage("Serbest kalemde tür gerekli.");
            RuleFor(x => x.Name).NotEmpty().MaximumLength(100).WithMessage("Serbest kalemde ad gerekli (en çok 100 karakter).");
            RuleFor(x => x.Unit).NotNull().IsInEnum().WithMessage("Serbest kalemde birim gerekli.");
            RuleFor(x => x.UnitPrice).NotNull().WithMessage("Serbest kalemde birim fiyat gerekli.");
            RuleFor(x => x).Must(x => x.Kind is null || x.Unit is null || VetPriceMapper.UnitMatchesKind(x.Kind.Value, x.Unit.Value))
                .WithMessage("Hizmet için birim 'Hizmet', ilaç için paket/doz/ml/adet/gram olmalıdır.").OverridePropertyName("unit");
        });
    }
}

internal static class VetRecordLoader
{
    public static async Task<List<VetRecordSummaryDto>> Summaries(AppDbContext db, Guid me, IReadOnlyList<VetRecord> records, bool revealPhone, CancellationToken ct)
    {
        var ids = records.Select(r => r.Id).ToList();
        var paid = await VetAccess.PaidByRecord(db, ids, ct);
        var tags = (await db.VetRecordAnimals.AsNoTracking().Where(a => ids.Contains(a.RecordId))
            .Join(db.Animals, a => a.AnimalId, x => x.Id, (a, x) => new { a.RecordId, x.EarTag }).ToListAsync(ct))
            .GroupBy(x => x.RecordId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.EarTag).Order().ToList());
        var parties = await VetPartyResolver.Load(db, me, records.Select(r => r.HouseholdId), records.Select(r => r.CustomerId), ct);
        return records.Select(r => Summary(r, paid.GetValueOrDefault(r.Id), tags.GetValueOrDefault(r.Id) ?? [], parties, revealPhone)).ToList();
    }

    public static VetRecordSummaryDto Summary(VetRecord r, decimal paid, IReadOnlyList<string> tags, VetPartyResolver parties, bool revealPhone) =>
        new(r.Id, r.PerformedAt, parties.Party(r.HouseholdId, r.CustomerId, revealPhone), r.Description, r.ServiceTotal, r.MedicineTotal, r.Total, paid,
            r.Status == VetRecordStatus.Cancelled ? 0m : VetCalculator.Outstanding(r.Total, paid), VetCalculator.PaymentStatus(r.Total, paid), r.Status,
            r.NextCheckDate, r.NextCheckKind, tags, r.Revision);

    public static async Task<VetRecord> LoadMine(AppDbContext db, Guid me, Guid id, CancellationToken ct) =>
        await db.VetRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.VetUserId == me, ct) ?? throw VetAccess.NotFound("İşlem");

    public static async Task<VetRecordDetailDto> Detail(AppDbContext db, Guid me, Guid id, CancellationToken ct)
    {
        var record = await LoadMine(db, me, id, ct);
        var summary = (await Summaries(db, me, [record], revealPhone: true, ct))[0];
        var lines = await db.VetRecordLines.AsNoTracking().Where(l => l.RecordId == id).OrderBy(l => l.SortOrder).ToListAsync(ct);
        var animals = await db.VetRecordAnimals.AsNoTracking().Where(a => a.RecordId == id).Join(db.Animals, a => a.AnimalId, x => x.Id, (a, x) => new { x.Id, x.EarTag })
            .OrderBy(a => a.EarTag).ToListAsync(ct);
        var animalRefs = animals.Select(a => new VetAnimalRefDto(a.Id, a.EarTag)).ToList();
        var revisions = await db.VetRecordRevisions.AsNoTracking().Where(r => r.RecordId == id).OrderBy(r => r.Revision).ToListAsync(ct);
        var userIds = revisions.Select(r => r.ChangedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var payments = await db.VetPaymentAllocations.AsNoTracking().Where(a => a.RecordId == id)
            .OrderBy(a => a.Payment.PaidAt).Select(a => new VetRecordPaymentRefDto(a.PaymentId, a.Payment.PaidAt, a.Payment.Method, a.Amount, a.Payment.CancelledAt != null)).ToListAsync(ct);
        return new VetRecordDetailDto(summary, record.InternalNote,
            lines.Select(l => new VetLineDto(l.Id, l.Kind, l.PriceItemId, l.Name, l.Unit, l.Quantity, l.UnitPrice, l.Amount)).ToList(), animalRefs,
            revisions.Select(r => new VetRevisionDto(r.Revision, r.ChangedAt, r.OldTotal, r.NewTotal, r.Reason, names.GetValueOrDefault(r.ChangedByUserId) ?? "",
                VetJson.ToElement(r.OldSnapshot), VetJson.ToElement(r.NewSnapshot))).ToList(),
            payments, record.CancelledAt, record.CancelReason);
    }

    /// <summary>
    /// Hayvanlar: hepsi var olmalı; yeni eklenenlerin (<paramref name="mustMatch"/>) güncel sahibi işlemin müşterisi olmalı
    /// (başka müşterinin hayvanı işleme bağlanamaz; küpe numarası sızmaz).
    /// </summary>
    public static async Task ValidateAnimals(AppDbContext db, IReadOnlyCollection<Guid> animalIds, IReadOnlySet<Guid> mustMatch, VetParty party, CancellationToken ct)
    {
        if (animalIds.Count == 0) return;
        var found = await db.Animals.AsNoTracking().Where(a => animalIds.Contains(a.Id)).Select(a => new { a.Id, a.OwnerHouseholdId, a.OwnerCustomerId }).ToListAsync(ct);
        if (found.Count != animalIds.Count) throw VetAccess.NotFound("Hayvan");
        if (found.Any(a => mustMatch.Contains(a.Id) && (a.OwnerHouseholdId != party.HouseholdId || a.OwnerCustomerId != party.CustomerId)))
            throw new ApiException(ApiErrorCodes.BadRequest, "Seçilen hayvanlardan biri bu müşteriye ait değil; önce hayvanın sahibini güncelleyin.");
    }

    public static DateTimeOffset ResolvePerformedAt(DateTimeOffset? given, DateTimeOffset now) => given ?? now;
}

// ---- Oluşturma ----
/// <summary>
/// Veteriner işlemi girer (yalnızca girene aittir). Müşteri: hane YA DA kendi üye dışı müşterisi. Kalemlerde birim fiyat işlem anında snapshot'lanır.
/// <c>RequestId</c> ile idempotent: aynı istek aynı veriyle tekrarlanırsa mevcut işlem döner (<c>alreadyExisted</c>); farklı veriyle 409. Cari hesaba YAZILMAZ.
/// </summary>
[RequirePermission(Perm.Vet.RecordsManage)]
public sealed record CreateVetRecordCommand(
    Guid RequestId, Guid? HouseholdId, Guid? CustomerId, DateTimeOffset? PerformedAt, string Description, string? InternalNote,
    DateOnly? NextCheckDate, VetCheckKind? NextCheckKind, IReadOnlyList<Guid>? AnimalIds, IReadOnlyList<VetLineInput> Lines) : ICommand<VetRecordResultDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => HouseholdId;
}

internal static class VetRecordCommonRules
{
    public static void Apply<T>(AbstractValidator<T> v, TimeProvider time, Func<T, DateTimeOffset?> performedAt, Func<T, string?> description, Func<T, string?> internalNote,
        Func<T, DateOnly?> nextCheckDate, Func<T, VetCheckKind?> nextCheckKind, Func<T, IReadOnlyList<Guid>?> animalIds)
    {
        v.RuleFor(x => performedAt(x)).Must(p => p is null || (p <= time.GetUtcNow().AddMinutes(VetLimits.ClockSkewMinutes) && p >= new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero)))
            .WithMessage("İşlem zamanı gelecekte ya da 2000 yılından önce olamaz.").OverridePropertyName("performedAt");
        v.RuleFor(x => description(x)).NotEmpty().WithMessage("İşlem/tanı açıklaması gerekli.").MaximumLength(1000).OverridePropertyName("description");
        v.RuleFor(x => internalNote(x)).MaximumLength(1000).OverridePropertyName("internalNote");
        v.RuleFor(x => nextCheckKind(x)).Must(k => k is null || Enum.IsDefined(k.Value)).OverridePropertyName("nextCheckKind");
        v.RuleFor(x => nextCheckDate(x)).Must(d => d is null || d <= TurkeyTime.ToLocalDate(time.GetUtcNow()).AddYears(VetLimits.MaxNextCheckYears))
            .WithMessage($"Sonraki kontrol tarihi en fazla {VetLimits.MaxNextCheckYears} yıl sonrası olabilir.").OverridePropertyName("nextCheckDate");
        v.RuleFor(x => nextCheckDate(x)).Must((x, d) => d is null || performedAt(x) is not { } p || d >= TurkeyTime.ToLocalDate(p))
            .WithMessage("Sonraki kontrol tarihi işlem gününden önce olamaz.").OverridePropertyName("nextCheckDate");
        v.RuleFor(x => animalIds(x)).Must(a => a is null || (a.Count <= VetLimits.MaxAnimalsPerRecord && a.Distinct().Count() == a.Count && a.All(g => g != Guid.Empty)))
            .WithMessage($"Hayvan listesi tekrarsız olmalı ve en fazla {VetLimits.MaxAnimalsPerRecord} hayvan içermelidir.").OverridePropertyName("animalIds");
    }
}

internal sealed class CreateVetRecordValidator : AbstractValidator<CreateVetRecordCommand>
{
    public CreateVetRecordValidator(TimeProvider time)
    {
        RuleFor(x => x.RequestId).NotEmpty().WithMessage("İstek kimliği (UUID) gerekli.");
        RuleFor(x => x).Must(x => (x.HouseholdId is null) != (x.CustomerId is null)).WithMessage("Müşteri olarak hane ya da üye dışı müşteriden tam biri seçilmelidir.").OverridePropertyName("customer");
        VetRecordCommonRules.Apply(this, time, x => x.PerformedAt, x => x.Description, x => x.InternalNote, x => x.NextCheckDate, x => x.NextCheckKind, x => x.AnimalIds);
        VetRecordRules.Lines(this, x => x.Lines);
    }
}

internal sealed class CreateVetRecordHandler(AppDbContext db, ICurrentUser user, TimeProvider time, IVetReminderPlanner planner) : ICommandHandler<CreateVetRecordCommand, VetRecordResultDto>
{
    public async Task<VetRecordResultDto> Handle(CreateVetRecordCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        // Aynı istek kimliği eşzamanlı gelirse sıraya girer: ikincisi birincinin sonucunu görür.
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.VetRequest(me, c.RequestId), ct);
        var hash = VetRequestHash.ForRecord(c);
        var existing = await db.VetRecords.AsNoTracking().FirstOrDefaultAsync(r => r.VetUserId == me && r.RequestId == c.RequestId, ct);
        if (existing is not null)
        {
            if (existing.RequestHash != hash)
                throw new ApiException(ApiErrorCodes.ClientIdReused, "Bu istek kimliği farklı bir işlemle kullanılmış.", StatusCodes.Status409Conflict);
            return new VetRecordResultDto(await VetRecordLoader.Detail(db, me, existing.Id, ct), true);
        }

        var now = time.GetUtcNow();
        var party = await VetAccess.ResolveParty(db, me, c.HouseholdId, c.CustomerId, requireActiveCustomer: true, ct);
        var animalIds = (c.AnimalIds ?? []).ToList();
        await VetRecordLoader.ValidateAnimals(db, animalIds, animalIds.ToHashSet(), party, ct);
        var lines = await VetLineBuilder.Build(db, me, c.Lines, new Dictionary<Guid, VetRecordLine>(), now, ct);
        var (service, medicine, total) = VetCalculator.Totals(lines.Select(l => (l.Kind, l.Amount)));

        var record = new VetRecord
        {
            Id = Guid.CreateVersion7(), VetUserId = me, HouseholdId = party.HouseholdId, CustomerId = party.CustomerId,
            PerformedAt = VetRecordLoader.ResolvePerformedAt(c.PerformedAt, now).ToUniversalTime(), Description = c.Description.Trim(), InternalNote = CreateAnimalHandler.Clean(c.InternalNote),
            NextCheckDate = c.NextCheckDate, NextCheckKind = c.NextCheckDate is null ? (VetCheckKind?)null : c.NextCheckKind ?? VetCheckKind.Checkup,
            ServiceTotal = service, MedicineTotal = medicine, Total = total, RequestId = c.RequestId, RequestHash = hash, CreatedAt = now, UpdatedAt = now,
        };
        db.VetRecords.Add(record);
        foreach (var l in lines) { l.RecordId = record.Id; db.VetRecordLines.Add(l); }
        foreach (var a in animalIds) db.VetRecordAnimals.Add(new VetRecordAnimal { RecordId = record.Id, AnimalId = a });
        await planner.Sync(record, ct);
        await db.SaveChangesAsync(ct);
        return new VetRecordResultDto(await VetRecordLoader.Detail(db, me, record.Id, ct), false);
    }
}

// ---- Düzeltme ----
/// <summary>
/// İşlemi düzeltir (tam değiştirme; müşteri değişmez, yanlış müşteri için işlemi iptal edip yenisini girin). Gerekçe zorunludur; eski ve yeni içerik
/// düzeltme geçmişine yazılır. Yeni toplam, işleme dağıtılmış ödemenin altına düşemez (409 <c>vet_record_has_payments</c>).
/// </summary>
[RequirePermission(Perm.Vet.RecordsManage)]
public sealed record UpdateVetRecordCommand(
    Guid Id, DateTimeOffset? PerformedAt, string Description, string? InternalNote, DateOnly? NextCheckDate, VetCheckKind? NextCheckKind,
    IReadOnlyList<Guid>? AnimalIds, IReadOnlyList<VetLineInput> Lines, string Reason) : ICommand<VetRecordDetailDto>;

internal sealed class UpdateVetRecordValidator : AbstractValidator<UpdateVetRecordCommand>
{
    public UpdateVetRecordValidator(TimeProvider time)
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Düzeltme gerekçesi zorunludur.").MinimumLength(3).MaximumLength(300);
        VetRecordCommonRules.Apply(this, time, x => x.PerformedAt, x => x.Description, x => x.InternalNote, x => x.NextCheckDate, x => x.NextCheckKind, x => x.AnimalIds);
        VetRecordRules.Lines(this, x => x.Lines);
    }
}

internal sealed class UpdateVetRecordHandler(AppDbContext db, ICurrentUser user, TimeProvider time, IVetReminderPlanner planner, IAuditContext audit)
    : ICommandHandler<UpdateVetRecordCommand, VetRecordDetailDto>
{
    public async Task<VetRecordDetailDto> Handle(UpdateVetRecordCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.VetRecords.AsNoTracking().Where(r => r.Id == c.Id && r.VetUserId == me).Select(r => new { r.HouseholdId, r.CustomerId }).FirstOrDefaultAsync(ct)
            ?? throw VetAccess.NotFound("İşlem");
        var party = new VetParty(head.HouseholdId, head.CustomerId);
        audit.OnBehalfOfHouseholdId = party.HouseholdId;
        await VetAccess.LockParty(db, me, party, ct); // ödeme/iptal ile aynı müşteri bazında sıraya girer

        var record = await db.VetRecords.FirstAsync(r => r.Id == c.Id, ct); // kilit altında taze okuma
        if (record.Status == VetRecordStatus.Cancelled)
            throw new ApiException(ApiErrorCodes.VetCancelled, "İptal edilmiş işlem düzeltilemez.", StatusCodes.Status409Conflict);

        var oldLines = await db.VetRecordLines.Where(l => l.RecordId == record.Id).ToListAsync(ct);
        var oldAnimals = await db.VetRecordAnimals.Where(a => a.RecordId == record.Id).ToListAsync(ct);
        var now = time.GetUtcNow();
        var newAnimalIds = (c.AnimalIds ?? []).ToList();
        var oldAnimalIds = oldAnimals.Select(a => a.AnimalId).ToHashSet();
        await VetRecordLoader.ValidateAnimals(db, newAnimalIds, newAnimalIds.Where(a => !oldAnimalIds.Contains(a)).ToHashSet(), party, ct);

        var newLines = await VetLineBuilder.Build(db, me, c.Lines, oldLines.ToDictionary(l => l.Id), now, ct);
        var (service, medicine, total) = VetCalculator.Totals(newLines.Select(l => (l.Kind, l.Amount)));
        var paid = (await VetAccess.PaidByRecord(db, [record.Id], ct)).GetValueOrDefault(record.Id);
        if (total < paid)
            throw new ApiException(ApiErrorCodes.VetRecordHasPayments,
                $"İşlem tutarı bu işleme dağıtılmış ödemenin ({paid:N2}) altına düşürülemez; önce ilgili ödemeyi geri alın.", StatusCodes.Status409Conflict);

        var performedAt = (c.PerformedAt ?? record.PerformedAt).ToUniversalTime(); // Npgsql yalnızca UTC ofsetini yazar
        var description = c.Description.Trim();
        var internalNote = CreateAnimalHandler.Clean(c.InternalNote);
        var checkKind = c.NextCheckDate is null ? (VetCheckKind?)null : c.NextCheckKind ?? VetCheckKind.Checkup;

        var oldSnapshot = VetJson.Snapshot(record, oldLines, oldAnimalIds);
        var newSnapshot = new VetSnapshot(performedAt.ToUniversalTime(), description, internalNote, c.NextCheckDate, checkKind, newAnimalIds.Order().ToList(),
            newLines.Select(l => new VetSnapshotLine(l.Kind, l.Name, l.Unit, l.Quantity, l.UnitPrice, l.Amount)).ToList(), service, medicine, total);
        var oldJson = VetJson.Serialize(oldSnapshot);
        var newJson = VetJson.Serialize(newSnapshot);
        if (oldJson == newJson) return await VetRecordLoader.Detail(db, me, record.Id, ct); // değişiklik yok: düzeltme kaydı açılmaz

        db.VetRecordLines.RemoveRange(oldLines);
        foreach (var l in newLines) { l.RecordId = record.Id; db.VetRecordLines.Add(l); }
        db.VetRecordAnimals.RemoveRange(oldAnimals.Where(a => !newAnimalIds.Contains(a.AnimalId)));
        foreach (var a in newAnimalIds.Where(a => !oldAnimalIds.Contains(a))) db.VetRecordAnimals.Add(new VetRecordAnimal { RecordId = record.Id, AnimalId = a });

        record.PerformedAt = performedAt; record.Description = description; record.InternalNote = internalNote;
        record.NextCheckDate = c.NextCheckDate; record.NextCheckKind = checkKind;
        record.ServiceTotal = service; record.MedicineTotal = medicine; record.Total = total;
        record.Revision++; record.UpdatedAt = now;
        db.VetRecordRevisions.Add(new VetRecordRevision
        {
            Id = Guid.CreateVersion7(), RecordId = record.Id, Revision = record.Revision, OldSnapshot = oldJson, NewSnapshot = newJson,
            OldTotal = oldSnapshot.Total, NewTotal = total, Reason = c.Reason.Trim(), ChangedByUserId = me, ChangedAt = now,
        });
        await planner.Sync(record, ct); // tarih değiştiyse hatırlatma güncellenir
        await db.SaveChangesAsync(ct);
        return await VetRecordLoader.Detail(db, me, record.Id, ct);
    }
}

// ---- İptal ----
/// <summary>İşlemi gerekçeyle iptal eder (silinmez). Bu işleme dağıtılmış (iptal edilmemiş) ödeme varsa önce ödeme geri alınmalıdır (409). Zaten iptal edilmişse sonucu döner.</summary>
[RequirePermission(Perm.Vet.RecordsManage)]
public sealed record CancelVetRecordCommand(Guid Id, string Reason) : ICommand<VetRecordDetailDto>;

internal sealed class CancelVetRecordValidator : AbstractValidator<CancelVetRecordCommand>
{
    public CancelVetRecordValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("İptal gerekçesi zorunludur.").MinimumLength(3).MaximumLength(300);
    }
}

internal sealed class CancelVetRecordHandler(AppDbContext db, ICurrentUser user, TimeProvider time, IVetReminderPlanner planner, IAuditContext audit)
    : ICommandHandler<CancelVetRecordCommand, VetRecordDetailDto>
{
    public async Task<VetRecordDetailDto> Handle(CancelVetRecordCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.VetRecords.AsNoTracking().Where(r => r.Id == c.Id && r.VetUserId == me).Select(r => new { r.HouseholdId, r.CustomerId }).FirstOrDefaultAsync(ct)
            ?? throw VetAccess.NotFound("İşlem");
        var party = new VetParty(head.HouseholdId, head.CustomerId);
        audit.OnBehalfOfHouseholdId = party.HouseholdId;
        await VetAccess.LockParty(db, me, party, ct);

        var record = await db.VetRecords.FirstAsync(r => r.Id == c.Id, ct);
        if (record.Status == VetRecordStatus.Cancelled) return await VetRecordLoader.Detail(db, me, record.Id, ct);
        var paid = (await VetAccess.PaidByRecord(db, [record.Id], ct)).GetValueOrDefault(record.Id);
        if (paid > 0)
            throw new ApiException(ApiErrorCodes.VetRecordHasPayments, "Bu işleme dağıtılmış ödeme var; işlemi iptal etmeden önce ilgili ödemeyi geri alın.", StatusCodes.Status409Conflict);
        var now = time.GetUtcNow();
        record.Status = VetRecordStatus.Cancelled; record.CancelledAt = now; record.CancelledByUserId = me; record.CancelReason = c.Reason.Trim(); record.UpdatedAt = now;
        await planner.Sync(record, ct); // bekleyen hatırlatma iptal edilir
        await db.SaveChangesAsync(ct);
        return await VetRecordLoader.Detail(db, me, record.Id, ct);
    }
}

// ---- Liste ----
/// <param name="Count">Süzgece uyan iptal edilmemiş işlem sayısı.</param>
public sealed record VetRecordTotalsDto(int Count, decimal ServiceTotal, decimal MedicineTotal, decimal Total, decimal Paid, decimal Outstanding);

public sealed record VetRecordListDto(PagedResult<VetRecordSummaryDto> Records, VetRecordTotalsDto Totals);

internal static class VetRecordFilters
{
    public static IQueryable<VetRecord> ByPaymentStatus(AppDbContext db, IQueryable<VetRecord> q, VetPaymentStatus status) => status switch
    {
        VetPaymentStatus.Unpaid => q.Where(r => r.Total > 0 && (db.VetPaymentAllocations.Where(a => a.RecordId == r.Id && a.Payment.CancelledAt == null).Sum(a => (decimal?)a.Amount) ?? 0m) == 0m),
        VetPaymentStatus.Partial => q.Where(r => (db.VetPaymentAllocations.Where(a => a.RecordId == r.Id && a.Payment.CancelledAt == null).Sum(a => (decimal?)a.Amount) ?? 0m) > 0m
            && (db.VetPaymentAllocations.Where(a => a.RecordId == r.Id && a.Payment.CancelledAt == null).Sum(a => (decimal?)a.Amount) ?? 0m) < r.Total),
        _ => q.Where(r => (db.VetPaymentAllocations.Where(a => a.RecordId == r.Id && a.Payment.CancelledAt == null).Sum(a => (decimal?)a.Amount) ?? 0m) >= r.Total),
    };

    public static IQueryable<VetRecord> ByDates(IQueryable<VetRecord> q, DateOnly? from, DateOnly? to)
    {
        if (from is { } f) { var start = TurkeyTime.StartOfDay(f); q = q.Where(r => r.PerformedAt >= start); }
        if (to is { } t) { var end = TurkeyTime.StartOfDay(t.AddDays(1)); q = q.Where(r => r.PerformedAt < end); }
        return q;
    }

    public static async Task<VetRecordTotalsDto> Totals(AppDbContext db, IQueryable<VetRecord> activeQuery, CancellationToken ct)
    {
        var agg = await activeQuery.GroupBy(_ => 1).Select(g => new { Count = g.Count(), Service = g.Sum(r => r.ServiceTotal), Medicine = g.Sum(r => r.MedicineTotal), Total = g.Sum(r => r.Total) }).FirstOrDefaultAsync(ct);
        if (agg is null) return new VetRecordTotalsDto(0, 0, 0, 0, 0, 0);
        var ids = activeQuery.Select(r => r.Id);
        var paid = await db.VetPaymentAllocations.AsNoTracking().Where(a => a.Payment.CancelledAt == null && ids.Contains(a.RecordId)).SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;
        return new VetRecordTotalsDto(agg.Count, agg.Service, agg.Medicine, agg.Total, paid, Math.Max(0m, agg.Total - paid));
    }
}

/// <summary>
/// Veterinerin kendi işlem listesi: tarih aralığı (Türkiye günü), müşteri (hane/üye dışı), hayvan ve ödeme durumu süzgeçleri; toplamlar süzgece uyan TÜM işlemler üzerindendir.
/// Ödeme durumu süzgeci iptal edilmiş işlemleri hariç tutar. Telefonlar maskelidir.
/// </summary>
[RequirePermission(Perm.Vet.RecordsView)]
public sealed record ListVetRecordsQuery(
    DateOnly? From, DateOnly? To, Guid? HouseholdId, Guid? CustomerId, Guid? AnimalId, VetPaymentStatus? PaymentStatus, bool IncludeCancelled, int Page = 1, int PageSize = 20)
    : IQuery<VetRecordListDto>;

internal sealed class ListVetRecordsHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListVetRecordsQuery, VetRecordListDto>
{
    public async Task<VetRecordListDto> Handle(ListVetRecordsQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        if (q.From is { } f && q.To is { } t && f > t) throw new ApiException(ApiErrorCodes.BadRequest, "Başlangıç tarihi bitişten sonra olamaz.");
        var query = VetRecordFilters.ByDates(db.VetRecords.AsNoTracking().Where(r => r.VetUserId == me), q.From, q.To);
        if (q.HouseholdId is { } h) query = query.Where(r => r.HouseholdId == h);
        if (q.CustomerId is { } cid) query = query.Where(r => r.CustomerId == cid);
        if (q.AnimalId is { } aid) query = query.Where(r => db.VetRecordAnimals.Any(a => a.RecordId == r.Id && a.AnimalId == aid));
        if (q.PaymentStatus is { } ps) query = VetRecordFilters.ByPaymentStatus(db, query.Where(r => r.Status == VetRecordStatus.Active), ps);
        else if (!q.IncludeCancelled) query = query.Where(r => r.Status == VetRecordStatus.Active);

        var totals = await VetRecordFilters.Totals(db, query.Where(r => r.Status == VetRecordStatus.Active), ct);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(r => r.PerformedAt).ThenByDescending(r => r.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new VetRecordListDto(new PagedResult<VetRecordSummaryDto>(await VetRecordLoader.Summaries(db, me, rows, revealPhone: false, ct), page, size, count), totals);
    }
}

/// <summary>İşlem ayrıntısı (iç not, kalemler, hayvanlar, düzeltme geçmişi, ödemeler). Başkasının işlemi 404.</summary>
[RequirePermission(Perm.Vet.RecordsView)]
public sealed record GetVetRecordQuery(Guid Id) : IQuery<VetRecordDetailDto>;

internal sealed class GetVetRecordHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetVetRecordQuery, VetRecordDetailDto>
{
    public Task<VetRecordDetailDto> Handle(GetVetRecordQuery q, CancellationToken ct) => VetRecordLoader.Detail(db, user.UserId!.Value, q.Id, ct);
}
