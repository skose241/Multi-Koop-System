using Microsoft.AspNetCore.Mvc;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Veterinary.Domain;
using MultiKoop.Api.Modules.Veterinary.Features;
using MultiKoop.Api.Modules.Veterinary.Services;

namespace MultiKoop.Api.Modules.Veterinary;

public sealed record CreateAnimalRequest(string EarTag, AnimalSpecies Species, string? Breed, AnimalSex Sex, DateOnly? BirthDate, string? Name, string? Notes, Guid? OwnerHouseholdId, Guid? OwnerCustomerId);
public sealed record CreateVetCustomerRequest(string Name, string Phone, string? Village, string? Note);
public sealed record CreateVetPriceItemRequest(string Name, VetItemKind Kind, VetUnit Unit, decimal Price);
public sealed record CreateVetRecordRequest(
    Guid RequestId, Guid? HouseholdId, Guid? CustomerId, DateTimeOffset? PerformedAt, string Description, string? InternalNote, DateOnly? NextCheckDate, VetCheckKind? NextCheckKind,
    IReadOnlyList<Guid>? AnimalIds, IReadOnlyList<VetLineInput> Lines);
public sealed record RecordVetPaymentRequest(
    Guid RequestId, Guid? HouseholdId, Guid? CustomerId, decimal Amount, DateTimeOffset? PaidAt, VetPaymentMethod Method, string? Note, IReadOnlyList<VetAllocationInput>? Allocations);
public sealed record UpdateAnimalRequest(string EarTag, AnimalSpecies Species, string? Breed, AnimalSex Sex, DateOnly? BirthDate, string? Name, string? Notes);
public sealed record SetAnimalStatusRequest(AnimalStatus Status, DateOnly? StatusDate);
public sealed record ChangeAnimalOwnerRequest(Guid? OwnerHouseholdId, Guid? OwnerCustomerId, string? Note);
public sealed record UpdateVetCustomerRequest(string Name, string Phone, string? Village, string? Note, bool IsActive);
public sealed record UpdateVetPriceItemRequest(string Name, bool IsActive);
public sealed record SetVetPriceRequest(decimal Price);
public sealed record UpdateVetRecordRequest(
    DateTimeOffset? PerformedAt, string Description, string? InternalNote, DateOnly? NextCheckDate, VetCheckKind? NextCheckKind,
    IReadOnlyList<Guid>? AnimalIds, IReadOnlyList<VetLineInput> Lines, string Reason);
public sealed record ReasonRequest(string Reason);

/// <summary>
/// Veteriner modülü (Faz 4). Cari hesap defterine ASLA bağlanmaz: veteriner kayıtları ve ödemeleri hakedişi/mutabakatı etkilemez.
/// Her işlem yalnızca onu giren veterinere aittir; çiftçi kendi hanesinin işlemlerini görür; yönetim kurulu/muhasebe/sistem sahibi görmez.
/// </summary>
public static class VeterinaryModule
{
    public static IServiceCollection AddVeterinaryModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<VetOptions>(configuration.GetSection(VetOptions.Section));
        // TÜRKVET: gerçek entegrasyon yayın öncesine bırakıldı; arayüz + bağlı olmayan uygulama.
        services.AddSingleton<ITurkvetClient, NoOpTurkvetClient>();
        services.AddScoped<IVetReminderPlanner, VetReminderPlanner>();
        services.AddScoped<IVetReminderProcessor, VetReminderProcessor>();
        services.AddHostedService<VetReminderWorker>();
        return services;
    }

    public static IEndpointRouteBuilder MapVeterinaryEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/vet").WithTags("Veteriner").RequireAuthorization();

        // ---- Hayvanlar (veteriner) ----
        g.MapGet("animals", (IDispatcher d, string? search, AnimalSpecies? species, AnimalStatus? status, Guid? householdId, Guid? customerId, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListAnimalsQuery(search, species, status, householdId, customerId, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListVetAnimals").WithSummary("Hayvan listesi (veteriner; hayvan kayıtları veterinerler arasında ortaktır).").Produces<PagedResult<AnimalDto>>();
        g.MapGet("animals/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetAnimalQuery(id), ct))
            .WithName("GetVetAnimal").WithSummary("Hayvan ayrıntısı ve sahiplik geçmişi.").Produces<AnimalDetailDto>();
        g.MapPost("animals", async (IDispatcher d, CreateAnimalRequest r, CancellationToken ct) =>
            {
                var result = await d.Send(new CreateAnimalCommand(r.EarTag, r.Species, r.Breed, r.Sex, r.BirthDate, r.Name, r.Notes, r.OwnerHouseholdId, r.OwnerCustomerId), ct);
                return Results.Created($"/api/vet/animals/{result.Id}", result);
            })
            .WithName("CreateVetAnimal").WithSummary("Hayvan kaydeder (küpe numarası tekil; boşluk/büyük-küçük harf normalize edilir). Sahip: hane ya da kendi üye dışı müşterisi.").Produces<AnimalDto>(StatusCodes.Status201Created);
        g.MapPut("animals/{id:guid}", (IDispatcher d, Guid id, UpdateAnimalRequest r, CancellationToken ct) =>
                d.Send(new UpdateAnimalCommand(id, r.EarTag, r.Species, r.Breed, r.Sex, r.BirthDate, r.Name, r.Notes), ct))
            .WithName("UpdateVetAnimal").WithSummary("Hayvan bilgilerini düzenler.").Produces<AnimalDto>();
        g.MapPost("animals/{id:guid}/status", (IDispatcher d, Guid id, SetAnimalStatusRequest r, CancellationToken ct) => d.Send(new SetAnimalStatusCommand(id, r.Status, r.StatusDate), ct))
            .WithName("SetVetAnimalStatus").WithSummary("Hayvanın durumunu (aktif/satıldı/öldü/kesildi) tarihiyle değiştirir.").Produces<AnimalDto>();
        g.MapPost("animals/{id:guid}/owner", (IDispatcher d, Guid id, ChangeAnimalOwnerRequest r, CancellationToken ct) =>
                d.Send(new ChangeAnimalOwnerCommand(id, r.OwnerHouseholdId, r.OwnerCustomerId, r.Note), ct))
            .WithName("ChangeVetAnimalOwner").WithSummary("Hayvanın sahibini değiştirir; önceki sahiplik geçmişte tarihiyle kalır.").Produces<AnimalDetailDto>();

        // ---- Üye dışı müşteriler ----
        g.MapGet("customers", (IDispatcher d, string? search, bool? includeInactive, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListVetCustomersQuery(search, includeInactive ?? false, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListVetCustomers").WithSummary("Kendi üye dışı müşterilerim (telefon maskeli).").Produces<PagedResult<VetCustomerDto>>();
        g.MapGet("customers/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetVetCustomerQuery(id), ct))
            .WithName("GetVetCustomer").WithSummary("Müşteri ayrıntısı (telefon açık; yalnızca kaydı oluşturan veteriner).").Produces<VetCustomerDto>();
        g.MapPost("customers", async (IDispatcher d, CreateVetCustomerRequest r, CancellationToken ct) =>
            {
                var result = await d.Send(new CreateVetCustomerCommand(r.Name, r.Phone, r.Village, r.Note), ct);
                return Results.Created($"/api/vet/customers/{result.Id}", result);
            })
            .WithName("CreateVetCustomer").WithSummary("Üye dışı müşteri ekler (ad + telefon; isteğe bağlı köy/not).").Produces<VetCustomerDto>(StatusCodes.Status201Created);
        g.MapPut("customers/{id:guid}", (IDispatcher d, Guid id, UpdateVetCustomerRequest r, CancellationToken ct) =>
                d.Send(new UpdateVetCustomerCommand(id, r.Name, r.Phone, r.Village, r.Note, r.IsActive), ct))
            .WithName("UpdateVetCustomer").WithSummary("Üye dışı müşteriyi düzenler / pasifleştirir.").Produces<VetCustomerDto>();

        // ---- Fiyat listesi ----
        g.MapGet("price-items", (IDispatcher d, VetItemKind? kind, bool? includeInactive, string? search, CancellationToken ct) =>
                d.Query(new ListVetPriceItemsQuery(kind, includeInactive ?? false, search), ct))
            .WithName("ListVetPriceItems").WithSummary("Kendi hizmet/ilaç kalemlerim ve güncel fiyatları.").Produces<IReadOnlyList<VetPriceItemDto>>();
        g.MapPost("price-items", async (IDispatcher d, CreateVetPriceItemRequest r, CancellationToken ct) =>
            {
                var result = await d.Send(new CreateVetPriceItemCommand(r.Name, r.Kind, r.Unit, r.Price), ct);
                return Results.Created($"/api/vet/price-items/{result.Id}", result);
            })
            .WithName("CreateVetPriceItem").WithSummary("Fiyat kalemi ve ilk fiyatı ekler.").Produces<VetPriceItemDto>(StatusCodes.Status201Created);
        g.MapPut("price-items/{id:guid}", (IDispatcher d, Guid id, UpdateVetPriceItemRequest r, CancellationToken ct) => d.Send(new UpdateVetPriceItemCommand(id, r.Name, r.IsActive), ct))
            .WithName("UpdateVetPriceItem").WithSummary("Kalemin adını değiştirir / aktif-pasif yapar (tür ve birim değişmez).").Produces<VetPriceItemDto>();
        g.MapPost("price-items/{id:guid}/price", (IDispatcher d, Guid id, SetVetPriceRequest r, CancellationToken ct) => d.Send(new SetVetPriceCommand(id, r.Price), ct))
            .WithName("SetVetPrice").WithSummary("Yeni fiyat sürümü ekler (şu andan itibaren; yalnızca gelecekteki işlemleri etkiler, geçmiş işlemler kendi fiyatını korur).").Produces<VetPriceItemDto>();
        g.MapGet("price-items/{id:guid}/history", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetVetPriceHistoryQuery(id), ct))
            .WithName("GetVetPriceHistory").WithSummary("Kalemin fiyat geçmişi.").Produces<IReadOnlyList<VetPriceVersionDto>>();

        // ---- İşlemler ----
        g.MapPost("records", (IDispatcher d, CreateVetRecordRequest r, CancellationToken ct) =>
                d.Send(new CreateVetRecordCommand(r.RequestId, r.HouseholdId, r.CustomerId, r.PerformedAt, r.Description, r.InternalNote, r.NextCheckDate, r.NextCheckKind, r.AnimalIds, r.Lines), ct))
            .WithName("CreateVetRecord")
            .WithSummary("Veteriner işlemi girer (hane ya da üye dışı müşteri; bir veya birden çok hayvan; hizmet + ilaç kalemleri; fiyat snapshot'ı). requestId ile idempotent. Cari hesaba yazılmaz.")
            .Produces<VetRecordResultDto>();
        g.MapGet("records", (IDispatcher d, DateOnly? from, DateOnly? to, Guid? householdId, Guid? customerId, Guid? animalId, VetPaymentStatus? paymentStatus, bool? includeCancelled, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListVetRecordsQuery(from, to, householdId, customerId, animalId, paymentStatus, includeCancelled ?? false, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListVetRecords").WithSummary("Kendi işlemlerim: tarih aralığı, müşteri, hayvan, ödeme durumu süzgeçleri; toplamlar süzgeçteki tüm işlemler üzerinden.").Produces<VetRecordListDto>();
        g.MapGet("records/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetVetRecordQuery(id), ct))
            .WithName("GetVetRecord").WithSummary("İşlem ayrıntısı: iç not, kalemler, hayvanlar, düzeltme geçmişi, ödemeler. Başkasının işlemi 404.").Produces<VetRecordDetailDto>();
        g.MapPut("records/{id:guid}", (IDispatcher d, Guid id, UpdateVetRecordRequest r, CancellationToken ct) =>
                d.Send(new UpdateVetRecordCommand(id, r.PerformedAt, r.Description, r.InternalNote, r.NextCheckDate, r.NextCheckKind, r.AnimalIds, r.Lines, r.Reason), ct))
            .WithName("UpdateVetRecord")
            .WithSummary("İşlemi düzeltir (gerekçe zorunlu; eski/yeni içerik düzeltme geçmişine yazılır). Yeni toplam ödenen tutarın altına inemez (409 vet_record_has_payments).")
            .Produces<VetRecordDetailDto>();
        g.MapPost("records/{id:guid}/cancel", (IDispatcher d, Guid id, ReasonRequest r, CancellationToken ct) => d.Send(new CancelVetRecordCommand(id, r.Reason), ct))
            .WithName("CancelVetRecord").WithSummary("İşlemi gerekçeyle iptal eder (silinmez). Ödemesi varsa önce ödeme geri alınmalı (409 vet_record_has_payments).").Produces<VetRecordDetailDto>();

        // ---- Ödemeler (elden) ----
        g.MapPost("payments", (IDispatcher d, RecordVetPaymentRequest r, CancellationToken ct) =>
                d.Send(new RecordVetPaymentCommand(r.RequestId, r.HouseholdId, r.CustomerId, r.Amount, r.PaidAt, r.Method, r.Note, r.Allocations), ct))
            .WithName("RecordVetPayment")
            .WithSummary("Elden ödeme kaydeder; işlemlere dağıtılır (allocations verilmezse en eski ödenmemişten otomatik). Fazla ödeme kabul edilmez (409 vet_payment_exceeds_balance). requestId ile idempotent.")
            .Produces<VetPaymentResultDto>();
        g.MapGet("payments", (IDispatcher d, DateOnly? from, DateOnly? to, Guid? householdId, Guid? customerId, bool? includeCancelled, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListVetPaymentsQuery(from, to, householdId, customerId, includeCancelled ?? false, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListVetPayments").WithSummary("Kendi ödemelerim (tarih/müşteri süzgeçli; toplam iptal edilmeyenler).").Produces<VetPaymentListDto>();
        g.MapGet("payments/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetVetPaymentQuery(id), ct))
            .WithName("GetVetPayment").WithSummary("Ödeme ayrıntısı ve dağıtımları.").Produces<VetPaymentDto>();
        g.MapPost("payments/{id:guid}/cancel", (IDispatcher d, Guid id, ReasonRequest r, CancellationToken ct) => d.Send(new CancelVetPaymentCommand(id, r.Reason), ct))
            .WithName("CancelVetPayment").WithSummary("Ödemeyi gerekçeyle iptal eder; dağıtımları geri alınır.").Produces<VetPaymentDto>();

        // ---- Özet ve raporlar ----
        g.MapGet("balances", (IDispatcher d, string? search, bool? onlyOutstanding, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListVetBalancesQuery(search, onlyOutstanding ?? false, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListVetBalances").WithSummary("Müşteri bazında borç/ödeme özeti.").Produces<VetBalanceListDto>();
        g.MapGet("balances/detail", (IDispatcher d, Guid? householdId, Guid? customerId, CancellationToken ct) => d.Query(new GetVetBalanceQuery(householdId, customerId), ct))
            .WithName("GetVetBalance").WithSummary("Tek müşterinin özeti ve açık işlemleri (ödeme dağıtım ekranı için).").Produces<VetBalanceDetailDto>();
        g.MapGet("reports/income", (IDispatcher d, DateOnly from, DateOnly to, VetIncomeGroupBy? groupBy, CancellationToken ct) =>
                d.Query(new GetVetIncomeReportQuery(from, to, groupBy ?? VetIncomeGroupBy.Month), ct))
            .WithName("GetVetIncomeReport").WithSummary("Gelir takibi: dönem bazında hizmet/ilaç ayrı kazanç, tahsil edilen ve bekleyen, elden alınan nakit.").Produces<VetIncomeReportDto>();
        g.MapGet("upcoming-checks", (IDispatcher d, DateOnly? from, DateOnly? to, CancellationToken ct) => d.Query(new ListVetUpcomingChecksQuery(from, to), ct))
            .WithName("ListVetUpcomingChecks").WithSummary("Yaklaşan (ve from geçmişe alınırsa gecikmiş) kontroller; üye dışı müşteriler yalnızca burada görünür.").Produces<IReadOnlyList<VetUpcomingCheckDto>>();

        // ---- Çiftçi (kendi hanesi) ----
        var my = g.MapGroup("my");
        my.MapGet("animals", (IDispatcher d, AnimalStatus? status, int? page, int? pageSize, CancellationToken ct) => d.Query(new ListMyAnimalsQuery(status, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListMyAnimals").WithSummary("Hanemin hayvanları.").Produces<PagedResult<AnimalDto>>();
        my.MapGet("animals/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetMyAnimalQuery(id), ct))
            .WithName("GetMyAnimal").WithSummary("Hayvanım ve işlem geçmişi (tarih, işlem, ilaçlar, tutar, ödeme durumu).").Produces<MyAnimalDetailDto>();
        my.MapGet("records", (IDispatcher d, DateOnly? from, DateOnly? to, Guid? animalId, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListMyVetRecordsQuery(from, to, animalId, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListMyVetRecords").WithSummary("Hanemin veteriner işlemleri (tüm veterinerlerden; veterinerin iç notu gösterilmez).").Produces<PagedResult<MyVetRecordDto>>();
        my.MapGet("records/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetMyVetRecordQuery(id), ct))
            .WithName("GetMyVetRecord").WithSummary("Hanemin bir veteriner işlemi.").Produces<MyVetRecordDto>();
        my.MapGet("upcoming-checks", (IDispatcher d, int? days, CancellationToken ct) => d.Query(new ListMyUpcomingChecksQuery(days ?? 60), ct))
            .WithName("ListMyUpcomingChecks").WithSummary("Hanemin yaklaşan veteriner kontrolleri.").Produces<IReadOnlyList<MyUpcomingCheckDto>>();

        return app;
    }
}
