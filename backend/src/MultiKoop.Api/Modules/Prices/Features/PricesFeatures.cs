using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Prices.Domain;

namespace MultiKoop.Api.Modules.Prices.Features;

public sealed record PriceItemDto(
    Guid Id, string Code, string Name, LedgerUnit Unit, string Module,
    decimal? CurrentPrice, DateTimeOffset? CurrentValidFrom, decimal? NextPrice, DateTimeOffset? NextValidFrom);

/// <param name="VoidedAt">İptal zamanı; yalnızca <c>Prices.Manage</c> sahibine döner (diğerlerine iptal edilen sürüm hiç dönmez). İptal edilenler grafikte ve fiyat sorgularında yok sayılır.</param>
public sealed record PriceVersionDto(
    Guid Id, DateTimeOffset ValidFrom, decimal Price, string? Note, string? CreatedByName,
    DateTimeOffset? VoidedAt = null, string? VoidReason = null, string? VoidedByName = null);

/// <summary>Fiyat geçmişi (grafik için eskiden yeniye). <see cref="Versions"/> basamaklı fiyat noktalarıdır: her nokta bir sonrakine kadar geçerlidir.</summary>
public sealed record PriceHistoryDto(PriceItemDto Item, IReadOnlyList<PriceVersionDto> Versions);

public sealed record PriceAtDto(Guid ItemId, DateTimeOffset At, decimal? Price, DateTimeOffset? ValidFrom);
public sealed record PriceItemIdResult(Guid Id);
public sealed record PriceVersionIdResult(Guid Id, int NotifiedUserCount);

internal static class PriceMapping
{
    public static string UnitLabel(LedgerUnit u) => u switch
    {
        LedgerUnit.Kg => "kg", LedgerUnit.Bag => "çuval", LedgerUnit.Package => "paket", LedgerUnit.Hour => "saat", _ => u.ToString(),
    };

    public static async Task<List<PriceItemDto>> Project(AppDbContext db, IReadOnlyList<PriceItem> items, DateTimeOffset now, CancellationToken ct)
    {
        var ids = items.Select(i => i.Id).ToList();
        var versions = await db.PriceVersions.AsNoTracking().Where(v => v.VoidedAt == null && ids.Contains(v.PriceItemId)).ToListAsync(ct);
        return items.Select(i =>
        {
            var mine = versions.Where(v => v.PriceItemId == i.Id).OrderBy(v => v.ValidFrom).ToList();
            var current = mine.LastOrDefault(v => v.ValidFrom <= now);
            var next = mine.FirstOrDefault(v => v.ValidFrom > now);
            return new PriceItemDto(i.Id, i.Code, i.Name, i.Unit, i.Module, current?.Price, current?.ValidFrom, next?.Price, next?.ValidFrom);
        }).ToList();
    }
}

// ---- Okuma: giriş yapmış herkes (belgede tüm roller + hane sorumlusu) ----
[AuthenticatedOnly] // giriş yapmış HERKES (rolü/hanesi olmayan personel dahil); izin kontrolü yok
public sealed record ListPriceItemsQuery : IQuery<IReadOnlyList<PriceItemDto>>;

internal sealed class ListPriceItemsHandler(AppDbContext db, TimeProvider time) : IQueryHandler<ListPriceItemsQuery, IReadOnlyList<PriceItemDto>>
{
    public async Task<IReadOnlyList<PriceItemDto>> Handle(ListPriceItemsQuery q, CancellationToken ct)
    {
        var items = await db.PriceItems.AsNoTracking().OrderBy(i => i.Name).ToListAsync(ct);
        return await PriceMapping.Project(db, items, time.GetUtcNow(), ct);
    }
}

/// <summary>Fiyat geçmişi / grafik verisi. From/To verilirse aralık; From'dan önceki yürürlükteki sürüm de başlangıç noktası olarak dahil edilir.</summary>
[AuthenticatedOnly] // giriş yapmış HERKES (rolü/hanesi olmayan personel dahil); izin kontrolü yok
public sealed record GetPriceHistoryQuery(Guid ItemId, DateTimeOffset? From, DateTimeOffset? To) : IQuery<PriceHistoryDto>;

internal sealed class GetPriceHistoryHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<GetPriceHistoryQuery, PriceHistoryDto>
{
    public async Task<PriceHistoryDto> Handle(GetPriceHistoryQuery q, CancellationToken ct)
    {
        var item = await db.PriceItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == q.ItemId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Fiyat kalemi bulunamadı.", StatusCodes.Status404NotFound);
        var stored = await db.PriceVersions.AsNoTracking().Where(v => v.PriceItemId == q.ItemId).OrderBy(v => v.ValidFrom).ToListAsync(ct);
        var all = stored.Where(v => v.VoidedAt == null).ToList();
        IEnumerable<PriceVersion> versions = all;
        if (q.To is { } to) versions = versions.Where(v => v.ValidFrom <= to);
        if (q.From is { } from)
        {
            var startPoint = all.LastOrDefault(v => v.ValidFrom <= from);
            versions = versions.Where(v => v.ValidFrom >= from || v.Id == startPoint?.Id);
        }
        var list = versions.ToList();
        // İptal edilenler yalnızca fiyat yönetimi iznine sahip kullanıcıya döner (grafik/price-at hesabına girmez; istemci voidedAt ile ayırır).
        if (user.HasPermission(Perm.Prices.Manage))
            list = list.Concat(stored.Where(v => v.VoidedAt != null && (q.From is null || v.ValidFrom >= q.From) && (q.To is null || v.ValidFrom <= q.To)))
                .OrderBy(v => v.ValidFrom).ThenBy(v => v.CreatedAt).ToList();
        var userIds = list.SelectMany(v => new[] { v.CreatedByUserId, v.VoidedByUserId }).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var dto = (await PriceMapping.Project(db, [item], time.GetUtcNow(), ct))[0];
        return new PriceHistoryDto(dto, list.Select(v => new PriceVersionDto(v.Id, v.ValidFrom, v.Price, v.Note,
            v.CreatedByUserId is { } u ? names.GetValueOrDefault(u) : null,
            v.VoidedAt, v.VoidReason, v.VoidedByUserId is { } vu ? names.GetValueOrDefault(vu) : null)).ToList());
    }
}

/// <summary>Belirli andaki fiyat (boşsa şimdi). Henüz fiyat girilmemişse Price null.</summary>
[AuthenticatedOnly] // giriş yapmış HERKES (rolü/hanesi olmayan personel dahil); izin kontrolü yok
public sealed record GetPriceAtQuery(Guid ItemId, DateTimeOffset? At) : IQuery<PriceAtDto>;

internal sealed class GetPriceAtHandler(AppDbContext db, TimeProvider time) : IQueryHandler<GetPriceAtQuery, PriceAtDto>
{
    public async Task<PriceAtDto> Handle(GetPriceAtQuery q, CancellationToken ct)
    {
        if (!await db.PriceItems.AnyAsync(i => i.Id == q.ItemId, ct))
            throw new ApiException(ApiErrorCodes.NotFound, "Fiyat kalemi bulunamadı.", StatusCodes.Status404NotFound);
        var at = q.At ?? time.GetUtcNow();
        var v = await db.PriceVersions.AsNoTracking().Where(x => x.PriceItemId == q.ItemId && x.VoidedAt == null && x.ValidFrom <= at)
            .OrderByDescending(x => x.ValidFrom).FirstOrDefaultAsync(ct);
        return new PriceAtDto(q.ItemId, at, v?.Price, v?.ValidFrom);
    }
}

// ---- Yazma: muhasebe (Prices.Manage) ----
[RequirePermission(Perm.Prices.Manage)]
public sealed record CreatePriceItemCommand(string Code, string Name, LedgerUnit Unit, string Module) : ICommand<PriceItemIdResult>;

internal sealed class CreatePriceItemValidator : AbstractValidator<CreatePriceItemCommand>
{
    public CreatePriceItemValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[a-z][a-z0-9-]*$").WithMessage("Kod küçük harf, rakam ve tire içermeli (örn. yem-cuval).");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Unit).IsInEnum();
        RuleFor(x => x.Module).Must(m => LedgerSources.All.Contains(m) && m is not (LedgerSources.Ledger or LedgerSources.OpeningBalance or LedgerSources.Settlement))
            .WithMessage("Modül geçersiz (Milk, Shop, Advance, Feed, Goods, Water, Machine).");
    }
}

internal sealed class CreatePriceItemHandler(AppDbContext db, TimeProvider time) : ICommandHandler<CreatePriceItemCommand, PriceItemIdResult>
{
    public async Task<PriceItemIdResult> Handle(CreatePriceItemCommand c, CancellationToken ct)
    {
        if (await db.PriceItems.AnyAsync(i => i.Code == c.Code, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Aynı kodlu bir fiyat kalemi zaten var.", StatusCodes.Status409Conflict);
        var item = new PriceItem { Id = Guid.CreateVersion7(), Code = c.Code, Name = c.Name.Trim(), Unit = c.Unit, Module = c.Module, CreatedAt = time.GetUtcNow() };
        db.PriceItems.Add(item);
        await db.SaveChangesAsync(ct);
        return new PriceItemIdResult(item.Id);
    }
}

/// <summary>
/// Yeni fiyat sürümü ekler (eskisinin üzerine yazılmaz). Geçerlilik başlangıcı EN ERKEN YARIN (Türkiye günü) olabilir (kalemin hiç fiyatı yoksa ilk fiyat bugün olabilir): bugünkü ya da geriye dönük
/// fiyat, zaten yazılmış defter kayıtlarıyla (snapshot) çelişirdi. Kayıttan sonra tüm aktif kullanıcılara uygulama içi bildirim gider.
/// </summary>
[RequirePermission(Perm.Prices.Manage)]
public sealed record SetPriceCommand(Guid ItemId, decimal Price, DateOnly ValidFrom, string? Note) : ICommand<PriceVersionIdResult>;

internal sealed class SetPriceValidator : AbstractValidator<SetPriceCommand>
{
    public SetPriceValidator()
    {
        RuleFor(x => x.ItemId).NotEmpty();
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0).LessThan(1_000_000m).WithName("Fiyat")
            .Must(p => Math.Round(p, 4) == p).WithMessage("Fiyat en fazla 4 ondalık basamaklı olmalı.");
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

internal sealed class SetPriceHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<SetPriceCommand, PriceVersionIdResult>
{
    public async Task<PriceVersionIdResult> Handle(SetPriceCommand c, CancellationToken ct)
    {
        var item = await db.PriceItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == c.ItemId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Fiyat kalemi bulunamadı.", StatusCodes.Status404NotFound);
        var now = time.GetUtcNow();
        var today = TurkeyTime.ToLocalDate(now);
        // Kalemin hiç (iptal edilmemiş) fiyatı yoksa ilk fiyat BUGÜN başlayabilir (aksi halde süt vb. kayıtları fiyatsız kalırdı);
        // sonraki fiyatlar en erken yarın olabilir. Geçmiş tarih her durumda yasak.
        var hasAnyPrice = await db.PriceVersions.AnyAsync(v => v.PriceItemId == c.ItemId && v.VoidedAt == null, ct);
        var earliest = hasAnyPrice ? today.AddDays(1) : today;
        if (c.ValidFrom < earliest)
            throw new RequestValidationException(new Dictionary<string, string[]> { ["validFrom"] = [hasAnyPrice
                ? "Geçerlilik başlangıcı en erken yarın olabilir (bugün ve geçmiş için fiyat girilemez)."
                : "İlk fiyat en erken bugün başlayabilir (geçmiş tarih girilemez)."] });
        var validFrom = TurkeyTime.StartOfDay(c.ValidFrom);
        if (await db.PriceVersions.AnyAsync(v => v.PriceItemId == c.ItemId && v.VoidedAt == null && v.ValidFrom == validFrom, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu tarih için zaten bir fiyat var; fiyatlar değiştirilmez. Henüz yürürlüğe girmediyse iptal edip yenisini girin ya da başka bir tarih seçin.", StatusCodes.Status409Conflict);

        var version = new PriceVersion
        {
            Id = Guid.CreateVersion7(), PriceItemId = c.ItemId, ValidFrom = validFrom, Price = c.Price, Note = c.Note?.Trim(),
            CreatedAt = now, CreatedByUserId = user.UserId,
        };
        db.PriceVersions.Add(version);

        // Uygulama içi bildirim (kişisel veri yok; push'ta da aynı metin kullanılır).
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        var body = $"{item.Name} fiyatı {c.ValidFrom.ToString("d MMMM yyyy", tr)} tarihinden itibaren {c.Price.ToString("#,##0.00##", tr)} TL/{PriceMapping.UnitLabel(item.Unit)}.";
        var recipients = await db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active).Select(u => u.Id).ToListAsync(ct);
        foreach (var userId in recipients)
            db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = userId, Type = NotificationTypes.PriceChanged, Title = "Fiyat güncellendi", Body = body, CreatedAt = now });

        await db.SaveChangesAsync(ct);
        return new PriceVersionIdResult(version.Id, recipients.Count);
    }
}

// ---- İptal: yalnızca henüz yürürlüğe girmemiş sürüm ----
/// <summary>
/// Henüz yürürlüğe girmemiş (<c>ValidFrom</c> &gt; şimdi) bir fiyat sürümünü iptal eder. Sürüm SİLİNMEZ; iptal zamanı, iptal eden ve gerekçe ile işaretlenir.
/// Yürürlüğe girmiş sürüm iptal edilemez (409). Tüm aktif kullanıcılara "fiyat değişikliği iptal edildi" bildirimi gider.
/// </summary>
[RequirePermission(Perm.Prices.Manage)]
public sealed record VoidPriceVersionCommand(Guid VersionId, string Reason) : ICommand<PriceVersionIdResult>;

internal sealed class VoidPriceVersionValidator : AbstractValidator<VoidPriceVersionCommand>
{
    public VoidPriceVersionValidator()
    {
        RuleFor(x => x.VersionId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(3).MaximumLength(300).WithName("Gerekçe");
    }
}

internal sealed class VoidPriceVersionHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<VoidPriceVersionCommand, PriceVersionIdResult>
{
    public async Task<PriceVersionIdResult> Handle(VoidPriceVersionCommand c, CancellationToken ct)
    {
        var version = await db.PriceVersions.FirstOrDefaultAsync(v => v.Id == c.VersionId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Fiyat sürümü bulunamadı.", StatusCodes.Status404NotFound);
        var now = time.GetUtcNow();
        if (version.VoidedAt is not null)
            throw new ApiException(ApiErrorCodes.Conflict, "Bu fiyat sürümü zaten iptal edilmiş.", StatusCodes.Status409Conflict);
        if (version.ValidFrom <= now)
            throw new ApiException(ApiErrorCodes.Conflict, "Yürürlüğe girmiş fiyat iptal edilemez; yeni bir sürüm girin.", StatusCodes.Status409Conflict);
        var item = await db.PriceItems.AsNoTracking().FirstAsync(i => i.Id == version.PriceItemId, ct);

        version.VoidedAt = now;
        version.VoidedByUserId = user.UserId;
        version.VoidReason = c.Reason.Trim();

        var tr = CultureInfo.GetCultureInfo("tr-TR");
        var body = $"{item.Name} için {TurkeyTime.ToLocalDate(version.ValidFrom).ToString("d MMMM yyyy", tr)} tarihli fiyat değişikliği iptal edildi.";
        var recipients = await db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active).Select(u => u.Id).ToListAsync(ct);
        foreach (var userId in recipients)
            db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = userId, Type = NotificationTypes.PriceChangeVoided, Title = "Fiyat değişikliği iptal edildi", Body = body, CreatedAt = now });

        await db.SaveChangesAsync(ct);
        return new PriceVersionIdResult(version.Id, recipients.Count);
    }
}
