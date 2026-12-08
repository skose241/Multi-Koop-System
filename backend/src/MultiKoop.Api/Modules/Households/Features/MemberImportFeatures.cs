using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Households.Import;

namespace MultiKoop.Api.Modules.Households.Features;

public sealed record ImportRowPreviewDto(
    int RowNumber, string MemberNo, string FullName, string MaskedNationalId, ImportAction Action,
    IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <param name="FileSha256">İncelenen dosyanın SHA-256 özeti; uygulama çağrısında aynen geri gönderilir (farklı dosya 409 ile reddedilir).</param>
public sealed record MemberImportPreviewDto(
    int AddCount, int UpdateCount, int UnchangedCount, int ErrorCount, bool CanApply, string FileSha256, IReadOnlyList<ImportRowPreviewDto> Rows);

public sealed record MemberImportResultDto(int AddedCount, int UpdatedCount, int UnchangedCount);

/// <summary>Önizleme + uygulama ortak planı: dosya okunur, veritabanındaki durumla karşılaştırılır.</summary>
internal sealed class MemberImportPlanner(
    AppDbContext db, INationalIdProtector protector, IOptions<ExcelLimits> limits, IHostEnvironment env)
{
    public bool EnforceChecksum =>
        limits.Value.EnforceNationalIdChecksum ?? !(env.IsDevelopment() || env.IsEnvironment("Testing"));

    public async Task<IReadOnlyList<PlannedRow>> Plan(string fileName, byte[] content, CancellationToken ct)
    {
        var rows = MemberWorkbookReader.Read(fileName, content, limits.Value);
        var memberNos = rows.Select(r => r.MemberNo).Where(m => m.Length > 0).Distinct().ToList();
        var hashes = rows.Where(r => NationalId.HasValidFormat(r.NationalId)).Select(r => protector.Hash(r.NationalId)).Distinct().ToList();
        var phones = rows.Select(r => PhoneNumber.TryNormalize(r.Phone, out var p) ? p : null).Where(p => p is not null).Distinct().ToList();

        var households = await (
            from h in db.Households.AsNoTracking().Where(h => memberNos.Contains(h.MemberNo))
            join r in db.HouseholdResponsibles.AsNoTracking().Where(r => r.ValidTo == null) on h.Id equals r.HouseholdId into rs
            from r in rs.DefaultIfEmpty()
            select new ExistingHouseholdInfo(h.Id, h.MemberNo, h.DisplayName, r.PersonId,
                r.Person.NationalIdHash, r.Person.Phone, r.Person.FullName)).ToListAsync(ct);

        var persons = await db.Persons.AsNoTracking()
            .Where(p => hashes.Contains(p.NationalIdHash) || phones.Contains(p.Phone))
            .Select(p => new ExistingPersonInfo(p.Id, p.NationalIdHash, p.Phone,
                db.HouseholdResponsibles.Any(r => r.PersonId == p.Id && r.ValidTo == null),
                db.Users.Any(u => u.PersonId == p.Id && u.Status == UserStatus.Inactive)))
            .ToListAsync(ct);

        return ImportPlanner.Plan(rows, protector.Hash,
            households.ToDictionary(h => h.MemberNo),
            persons.ToDictionary(p => p.NationalIdHash),
            persons.ToDictionary(p => p.Phone),
            EnforceChecksum);
    }
}

// ---- Önizleme ----
[RequirePermission(Perm.Households.Import)]
public sealed record PreviewMemberImportQuery(string FileName, byte[] Content) : IQuery<MemberImportPreviewDto>;

internal sealed class PreviewMemberImportHandler(MemberImportPlanner planner) : IQueryHandler<PreviewMemberImportQuery, MemberImportPreviewDto>
{
    public async Task<MemberImportPreviewDto> Handle(PreviewMemberImportQuery q, CancellationToken ct)
    {
        var plan = await planner.Plan(q.FileName, q.Content, ct);
        var rows = plan.Select(p => new ImportRowPreviewDto(p.Input.RowNumber, p.Input.MemberNo, p.Input.FullName,
            NationalId.HasValidFormat(p.Input.NationalId) ? NationalId.Mask(p.Input.NationalId) : "", p.Action, p.Errors, p.Warnings)).ToList();
        int Count(ImportAction a) => plan.Count(p => p.Action == a);
        return new MemberImportPreviewDto(Count(ImportAction.Add), Count(ImportAction.Update), Count(ImportAction.Unchanged),
            Count(ImportAction.Error), Count(ImportAction.Error) == 0 && plan.Count > 0, ImportFileHash.Compute(q.Content), rows);
    }
}

// ---- Uygula (hepsi ya da hiçbiri) ----
[RequirePermission(Perm.Households.Import)]
public sealed record ApplyMemberImportCommand(string FileName, byte[] Content, string ExpectedSha256) : ICommand<MemberImportResultDto>;

internal sealed class ApplyMemberImportHandler(
    MemberImportPlanner planner, AppDbContext db, INationalIdProtector protector, IPermissionCache cache,
    IPostCommitActions postCommit, TimeProvider time) : ICommandHandler<ApplyMemberImportCommand, MemberImportResultDto>
{
    public async Task<MemberImportResultDto> Handle(ApplyMemberImportCommand c, CancellationToken ct)
    {
        ImportFileHash.EnsureMatches(c.ExpectedSha256, c.Content);
        var plan = await planner.Plan(c.FileName, c.Content, ct);
        if (plan.Count == 0) throw new ApiException(ApiErrorCodes.BadRequest, "Dosyada içe aktarılacak satır yok.");
        var failed = plan.Where(p => p.Action == ImportAction.Error).ToList();
        // Pasif kullanıcıya denk gelen satır: 409 (conflict). Açıklama kişisel veri içermez (yalnızca satır numaraları).
        var inactiveRows = failed.Where(p => p.Person is { UserInactive: true } && p.Errors.Contains(ImportPlanner.InactiveUserMessage)).ToList();
        if (inactiveRows.Count > 0)
            throw new ApiException(ApiErrorCodes.Conflict,
                $"Pasif kullanıcı hesabı olan kişiler var (satır: {string.Join(", ", inactiveRows.Take(20).Select(p => p.Input.RowNumber))}). " +
                "Önce kullanıcı yönetiminden hesapları yeniden aktifleştirin; Excel aktarımı pasif hesabı açmaz. Hiçbir satır uygulanmadı.",
                StatusCodes.Status409Conflict);
        if (failed.Count > 0)
            throw new RequestValidationException(failed.Take(100).ToDictionary(
                p => $"satir{p.Input.RowNumber}", p => p.Errors.ToArray()));

        var now = time.GetUtcNow();
        var existingUsers = await LoadUsers(plan, ct);
        var touchedPersons = new List<Guid>();

        foreach (var row in plan)
        {
            switch (row.Action)
            {
                case ImportAction.Update:
                {
                    var household = await db.Households.FirstAsync(h => h.Id == row.Household!.HouseholdId, ct);
                    household.DisplayName = row.Input.FullName;
                    var person = await db.Persons.FirstAsync(p => p.Id == row.Household!.ResponsiblePersonId, ct);
                    person.FullName = row.Input.FullName;
                    break;
                }
                case ImportAction.Add:
                {
                    var personId = row.Person?.PersonId ?? Guid.Empty;
                    if (personId == Guid.Empty)
                    {
                        var person = new Person
                        {
                            Id = Guid.CreateVersion7(), FullName = row.Input.FullName,
                            NationalIdEncrypted = protector.Encrypt(row.Input.NationalId), NationalIdHash = row.NationalIdHash!,
                            Phone = row.NormalizedPhone!, CreatedAt = now,
                        };
                        db.Persons.Add(person);
                        personId = person.Id;
                    }
                    if (!existingUsers.TryGetValue(personId, out var user))
                        db.Users.Add(new User { Id = Guid.CreateVersion7(), PersonId = personId, Status = UserStatus.NotActivated, CreatedAt = now });
                    else if (user.Status == UserStatus.Inactive) throw PersonRegistry.InactiveUser(); // yarış durumunda da pasif hesap açılmaz

                    var h = new Household
                    {
                        Id = Guid.CreateVersion7(), MemberNo = row.Input.MemberNo, DisplayName = row.Input.FullName,
                        Status = HouseholdStatus.Active, NotificationChannel = NotificationChannel.App, CreatedAt = now,
                    };
                    db.Households.Add(h);
                    db.HouseholdResponsibles.Add(new HouseholdResponsible { Id = Guid.CreateVersion7(), HouseholdId = h.Id, PersonId = personId, ValidFrom = now });
                    touchedPersons.Add(personId);
                    break;
                }
            }
        }
        await db.SaveChangesAsync(ct); // tek SaveChanges + dışarıdaki tek transaction: hepsi ya da hiçbiri

        postCommit.Add(async token => { foreach (var id in touchedPersons) await cache.InvalidatePerson(id, token); });
        return new MemberImportResultDto(
            plan.Count(p => p.Action == ImportAction.Add), plan.Count(p => p.Action == ImportAction.Update),
            plan.Count(p => p.Action == ImportAction.Unchanged));
    }

    private async Task<Dictionary<Guid, User>> LoadUsers(IReadOnlyList<PlannedRow> plan, CancellationToken ct)
    {
        var ids = plan.Where(p => p.Person is not null).Select(p => p.Person!.PersonId).ToList();
        return await db.Users.Where(u => ids.Contains(u.PersonId)).ToDictionaryAsync(u => u.PersonId, ct);
    }
}
