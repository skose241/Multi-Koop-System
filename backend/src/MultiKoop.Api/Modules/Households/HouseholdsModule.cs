using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Households.Features;

namespace MultiKoop.Api.Modules.Households;

public sealed record CreateHouseholdRequest(string MemberNo, string DisplayName, NotificationChannel NotificationChannel, ResponsibleInput Responsible);
public sealed record UpdateHouseholdRequest(string DisplayName);
public sealed record ChangeNotificationChannelRequest(NotificationChannel Channel);
public sealed record ChangeResponsibleRequest(ResponsibleInput NewResponsible);

public static class HouseholdsModule
{
    public static IServiceCollection AddHouseholdsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ExcelLimits>(configuration.GetSection(ExcelLimits.Section));
        services.AddScoped<MemberImportPlanner>();
        services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 8 * 1024 * 1024);
        return services;
    }

    public static IEndpointRouteBuilder MapHouseholdsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/households").WithTags("Haneler").RequireAuthorization();

        g.MapGet("", (IDispatcher d, string? search, HouseholdStatus? status, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListHouseholdsQuery(search, status, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListHouseholds").WithSummary("Haneleri listeler (arama: üye no, ad; sayfalı).")
            .Produces<PagedResult<HouseholdDto>>();

        g.MapGet("{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetHouseholdQuery(id), ct))
            .WithName("GetHousehold").WithSummary("Hane detayı (yetkiye göre ayrıntı).").Produces<HouseholdDetailDto>();

        g.MapPost("", async (IDispatcher d, CreateHouseholdRequest r, CancellationToken ct) =>
            {
                var result = await d.Send(new CreateHouseholdCommand(r.MemberNo, r.DisplayName, r.NotificationChannel, r.Responsible), ct);
                return Results.Created($"/api/households/{result.Id}", result);
            })
            .WithName("CreateHousehold").WithSummary("Hane oluşturur (ilk sorumlu ile).").Produces<HouseholdIdResult>(StatusCodes.Status201Created);

        g.MapPut("{id:guid}", (IDispatcher d, Guid id, UpdateHouseholdRequest r, CancellationToken ct) =>
                d.Send(new UpdateHouseholdCommand(id, r.DisplayName), ct))
            .WithName("UpdateHousehold").WithSummary("Hane görünen adını düzenler (üye no değişmez).").Produces<HouseholdIdResult>();

        g.MapPost("{id:guid}/deactivate", (IDispatcher d, Guid id, CancellationToken ct) =>
                d.Send(new SetHouseholdStatusCommand(id, HouseholdStatus.Inactive), ct))
            .WithName("DeactivateHousehold").WithSummary("Haneyi pasifleştirir.").Produces<HouseholdIdResult>();

        g.MapPost("{id:guid}/activate", (IDispatcher d, Guid id, CancellationToken ct) =>
                d.Send(new SetHouseholdStatusCommand(id, HouseholdStatus.Active), ct))
            .WithName("ActivateHousehold").WithSummary("Haneyi aktifleştirir.").Produces<HouseholdIdResult>();

        g.MapPut("{id:guid}/notification-channel", (IDispatcher d, Guid id, ChangeNotificationChannelRequest r, CancellationToken ct) =>
                d.Send(new ChangeNotificationChannelCommand(id, r.Channel), ct))
            .WithName("ChangeNotificationChannel").WithSummary("Bildirim kanalını değiştirir (kendi hanesi ya da yetkili personel).")
            .Produces<HouseholdIdResult>();

        g.MapPost("{id:guid}/responsible", (IDispatcher d, Guid id, ChangeResponsibleRequest r, CancellationToken ct) =>
                d.Send(new ChangeResponsibleCommand(id, r.NewResponsible), ct))
            .WithName("ChangeResponsible").WithSummary("Sorumlu değişimi: eski sorumluluk kapanır, yeni kişi (TC + telefon + ad) atanır.")
            .Produces<ChangeResponsibleResult>();

        g.MapPost("import/preview", async (IDispatcher d, IFormFile file, IOptions<ExcelLimits> limits, CancellationToken ct) =>
            {
                var (name, bytes) = await ReadUpload(file, limits.Value, ct);
                return await d.Query(new PreviewMemberImportQuery(name, bytes), ct);
            })
            .DisableAntiforgery() // bearer belirteçli API: çerez yok, CSRF söz konusu değil
            .WithName("PreviewMemberImport").WithSummary("Excel üye listesi önizlemesi (satır bazında eklenecek/güncellenecek/hata). Veri yazmaz.")
            .Accepts<IFormFile>("multipart/form-data").Produces<MemberImportPreviewDto>();

        g.MapPost("import/apply", async (IDispatcher d, IFormFile file, [FromForm] string expectedSha256, IOptions<ExcelLimits> limits, CancellationToken ct) =>
            {
                var (name, bytes) = await ReadUpload(file, limits.Value, ct);
                return await d.Send(new ApplyMemberImportCommand(name, bytes, expectedSha256), ct);
            })
            .DisableAntiforgery()
            .WithName("ApplyMemberImport").WithSummary("Excel üye listesini uygular (hepsi ya da hiçbiri; hata varsa hiçbir şey yazılmaz). Önizlemedeki dosya ve özeti (expectedSha256) gönderilir; farklı dosya 409 ile reddedilir.")
            .Accepts<IFormFile>("multipart/form-data").Produces<MemberImportResultDto>();

        return app;
    }

    internal static async Task<(string Name, byte[] Content)> ReadUpload(IFormFile file, ExcelLimits limits, CancellationToken ct)
    {
        if (file.Length > limits.MaxFileBytes)
            throw new ApiException(ApiErrorCodes.BadRequest, $"Dosya çok büyük (en fazla {limits.MaxFileBytes / (1024 * 1024)} MB).");
        await using var stream = file.OpenReadStream();
        using var ms = new MemoryStream((int)Math.Min(file.Length, limits.MaxFileBytes));
        await stream.CopyToAsync(ms, ct);
        return (Path.GetFileName(file.FileName), ms.ToArray());
    }
}
