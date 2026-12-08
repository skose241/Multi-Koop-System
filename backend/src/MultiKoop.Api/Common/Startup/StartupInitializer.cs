using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Common.Startup;

/// <summary>Sistem işlemleri (kurulum, seed) de audit'e "sistem" olarak ve not ile yazılır.</summary>
internal static class SystemOperation
{
    public static async Task Run(IServiceProvider root, string operation, string note, Func<IServiceProvider, Task> work, CancellationToken ct)
    {
        await using var scope = root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<IAuditContext>().Note = note;
        await sp.GetRequiredService<IAuditRecorder>().Run(operation, async () => { await work(sp); return 0; }, ct);
    }
}

/// <summary>
/// Açılış: (Development/Testing'de) migration -> eksik rolleri seed -> değişmezleri doğrula -> ilk sistem sahibi -> (Development) demo veri.
/// Testing ortamında yalnızca <c>Initialization:RunInTesting=true</c> ise çalışır.
/// </summary>
internal sealed class StartupInitializer(IServiceProvider services, IConfiguration config, IHostEnvironment env, ILogger<StartupInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        if (StartupGuards.IsDocumentGeneration) return;
        if (env.IsEnvironment("Testing") && !config.GetValue<bool>("Initialization:RunInTesting")) return;

        if (env.IsDevelopment() || env.IsEnvironment("Testing"))
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync(ct);
        }

        await SystemOperation.Run(services, Modules.Access.Features.SystemAuditOperations.RoleSeed, "kurulum: eksik rollerin eklenmesi", SeedRoles, ct);
        await VerifyInvariants(ct);
        await BootstrapSystemOwner(ct);
        await SystemOperation.Run(services, Modules.Access.Features.SystemAuditOperations.PriceItemSeed, "kurulum: süt fiyat kalemi", SeedPriceItems, ct);

        if (env.IsDevelopment() && config.GetValue<bool>("Seed:Demo:Enabled"))
        {
            await SystemOperation.Run(services, Modules.Access.Features.SystemAuditOperations.DemoSeed, "yalnızca Development: demo veri", DemoSeed.Run, ct);
            await SystemOperation.Run(services, Modules.Access.Features.SystemAuditOperations.DemoLedgerSeed, "yalnızca Development: demo cari hesap", DemoLedgerSeed.Run, ct);
            await SystemOperation.Run(services, Modules.Access.Features.SystemAuditOperations.DemoMilkSeed, "yalnızca Development: demo güzergah ve süt kayıtları", DemoMilkSeed.Run, ct);
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Süt fiyat kalemi (kg) yoksa ekler; fiyatı muhasebe girer. Diğer kalemleri muhasebe tanımlar.</summary>
    private static async Task SeedPriceItems(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        if (await db.PriceItems.AnyAsync(i => i.Code == "milk")) return;
        db.PriceItems.Add(new Modules.Prices.Domain.PriceItem
        {
            Id = Guid.CreateVersion7(), Code = "milk", Name = "Süt", Unit = Modules.Ledger.Domain.LedgerUnit.Kg,
            Module = Modules.Ledger.Domain.LedgerSources.Milk, CreatedAt = sp.GetRequiredService<TimeProvider>().GetUtcNow(),
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Yalnızca EKSİK rolleri ekler; var olan rolün izinlerine dokunmaz.</summary>
    private static async Task SeedRoles(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var time = sp.GetRequiredService<TimeProvider>();
        var existing = (await db.Roles.Select(r => r.Key).ToListAsync()).ToHashSet();
        foreach (var def in RoleSeed.Roles.Where(d => !existing.Contains(d.Key)))
        {
            var role = new Role
            {
                Id = Guid.CreateVersion7(), Key = def.Key, Name = def.Name, IsSystem = true,
                ForbidsFinancialPermissions = def.ForbidsFinancial, CreatedAt = time.GetUtcNow(),
                Permissions = def.Permissions.Select(c => new RolePermission { PermissionCode = c }).ToList(),
            };
            RoleRules.EnsurePermissionsAllowed(role, def.Permissions);
            db.Roles.Add(role);
        }
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Değişmezler (ihlalde açılış hata vererek durur; veritabanındaki veri düzeltilmeli):
    /// (1) sistem sahibi rolünde mali izin ya da beyaz liste dışı izin olmamalı ve çekirdek izinler (kullanıcı/rol yönetimi) bulunmalı;
    /// (2) hiçbir kullanıcıda hem sistem sahibi rolü hem mali rol olmamalı. Çıktıda kişisel veri yoktur.
    /// </summary>
    private async Task VerifyInvariants(CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var ownerRoles = await db.Roles.Where(r => r.ForbidsFinancialPermissions || r.Key == RoleSeed.SystemOwnerKey)
            .Select(r => new { r.Id, r.Name, Codes = r.Permissions.Select(p => p.PermissionCode).ToList() }).ToListAsync(ct);

        var financial = ownerRoles.SelectMany(r => r.Codes.Where(PermissionCatalog.IsFinancial).Select(c => $"{r.Name}/{c}")).ToList();
        if (financial.Count > 0)
            throw new InvalidOperationException(
                "Mali izin yasaklı role mali izin atanmış (belge: Alınan Kararlar 2): " + string.Join(", ", financial) +
                ". Veritabanındaki rol izinlerini düzeltin.");

        var notAllowed = ownerRoles.SelectMany(r => r.Codes.Where(c => PermissionCatalog.Exists(c) && !RoleSeed.SystemOwnerAllowedPermissions.Contains(c))
            .Select(c => $"{r.Name}/{c}")).ToList();
        if (notAllowed.Count > 0)
            throw new InvalidOperationException(
                "Sistem sahibi rolünde belgedeki SS sütunu dışında izin var (belge: Alınan Kararlar 7): " + string.Join(", ", notAllowed) +
                ". Veritabanındaki rol izinlerini düzeltin.");

        var missingCore = ownerRoles.SelectMany(r => RoleSeed.SystemOwnerCorePermissions.Where(c => !r.Codes.Contains(c)).Select(c => $"{r.Name}/{c}")).ToList();
        if (missingCore.Count > 0)
            throw new InvalidOperationException(
                "Sistem sahibi rolünde zorunlu izin eksik (belge: Alınan Kararlar 7): " + string.Join(", ", missingCore) +
                ". Veritabanındaki rol izinlerini düzeltin.");

        var ownerIds = ownerRoles.Select(r => r.Id).ToList();
        var rolePerms = await db.RolePermissions.Select(p => new { p.RoleId, p.PermissionCode }).ToListAsync(ct);
        var financialRoleIds = rolePerms.Where(p => PermissionCatalog.IsFinancial(p.PermissionCode)).Select(p => p.RoleId).ToHashSet();
        var userRoles = await db.UserRoles.Select(ur => new { ur.UserId, ur.RoleId }).ToListAsync(ct);
        var codesByRole = rolePerms.GroupBy(p => p.RoleId).ToDictionary(g => g.Key, g => g.Select(p => p.PermissionCode).ToList());
        var ownerUsers = userRoles.GroupBy(ur => ur.UserId).Where(g => g.Any(x => ownerIds.Contains(x.RoleId))).ToList();

        var both = ownerUsers.Count(g => g.Any(x => financialRoleIds.Contains(x.RoleId)));
        if (both > 0)
            throw new InvalidOperationException(
                $"{both} kullanıcıda hem sistem sahibi rolü hem mali rol var (belge: Alınan Kararlar 5). " +
                "Kurtarma: veritabanında bu kullanıcıların mali rol kaydını (user_roles) kaldırın ya da sistem sahibi rolünü kaldırın; ayrıntı README'de.");

        // Karar 9: SS'li her kullanıcının rol birleşimi beyaz listenin içinde olmalı.
        var overflow = ownerUsers.Count(g => RoleRules.OutsideWhitelist(g.SelectMany(x => codesByRole.GetValueOrDefault(x.RoleId) ?? [])).Count > 0);
        if (overflow > 0)
            throw new InvalidOperationException(
                $"{overflow} sistem sahibi kullanıcının rollerinin toplamı sistem sahibi izin listesini aşıyor (belge: Alınan Kararlar 9). " +
                "Kurtarma: bu kullanıcılardan beyaz liste dışı izin taşıyan rolleri (user_roles) kaldırın ya da o rollerden fazla izinleri (role_permissions) silin; ayrıntı README'de.");

        var unknown = rolePerms.Select(p => p.PermissionCode).Distinct();
        foreach (var code in unknown.Where(c => !PermissionCatalog.Exists(c)))
            logger.LogWarning("Veritabanında katalogda olmayan izin kodu var (yok sayılır): {Code}", code);
    }

    private async Task BootstrapSystemOwner(CancellationToken ct)
    {
        bool exists;
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            exists = await db.UserRoles.AnyAsync(ur => db.Roles.Any(r => r.Id == ur.RoleId && r.Key == RoleSeed.SystemOwnerKey), ct);
        }
        if (exists) return;

        var section = config.GetSection("Bootstrap:SystemOwner");
        var name = section["FullName"]; var tc = section["NationalId"]; var phone = section["Phone"];
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(tc) || string.IsNullOrWhiteSpace(phone))
        {
            logger.LogWarning("Sistemde sistem sahibi yok ve 'Bootstrap:SystemOwner' (FullName, NationalId, Phone) tanımlı değil; ilk sistem sahibi oluşturulamadı.");
            return;
        }
        if (!NationalId.IsValid(tc) || !PhoneNumber.TryNormalize(phone, out _))
            throw new InvalidOperationException("'Bootstrap:SystemOwner' TC veya telefon geçersiz.");

        await SystemOperation.Run(services, Modules.Access.Features.SystemAuditOperations.FirstSystemOwner, "kurulum yapılandırmasıyla", async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var registry = sp.GetRequiredService<IPersonRegistry>();
            var person = await registry.FindOrCreate(name, tc, phone, ct);
            var user = await registry.EnsureUser(person, ct);
            var role = await db.Roles.FirstAsync(r => r.Key == RoleSeed.SystemOwnerKey, ct);
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, AssignedAt = sp.GetRequiredService<TimeProvider>().GetUtcNow() });
            await db.SaveChangesAsync(ct);
        }, ct);
        logger.LogInformation("İlk sistem sahibi kurulum yapılandırmasından oluşturuldu.");
    }
}

/// <summary>Yalnızca Development: sahte (kontrol hanesi geçerli) TC'li demo hane ve personel.</summary>
internal static class DemoSeed
{
    public static async Task Run(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var registry = sp.GetRequiredService<IPersonRegistry>();
        var time = sp.GetRequiredService<TimeProvider>().GetUtcNow();
        if (await db.Households.AnyAsync(h => h.MemberNo.StartsWith("DEMO-"))) return;

        for (var i = 1; i <= 5; i++)
        {
            var person = await registry.FindOrCreate($"Demo Çiftçi {i}", NationalId.Complete($"3000000{i:00}"), $"555000010{i}", default);
            await registry.EnsureUser(person, default);
            var household = new Household
            {
                Id = Guid.CreateVersion7(), MemberNo = $"DEMO-{i:000}", DisplayName = person.FullName,
                Status = HouseholdStatus.Active, NotificationChannel = i % 2 == 0 ? NotificationChannel.Sms : NotificationChannel.App, CreatedAt = time,
            };
            db.Households.Add(household);
            db.HouseholdResponsibles.Add(new HouseholdResponsible { Id = Guid.CreateVersion7(), HouseholdId = household.Id, PersonId = person.Id, ValidFrom = time });
        }

        var staff = new (string Name, string Role)[]
        {
            ("Demo Kasiyer", "cashier"), ("Demo Muhasebe", "accounting"), ("Demo Yönetim Kurulu", "board"),
            ("Demo Süt Toplayıcı", "milk-collector"), ("Demo Sucu", "waterman"), ("Demo Veteriner", "veterinarian"),
        };
        for (var i = 0; i < staff.Length; i++)
        {
            var person = await registry.FindOrCreate(staff[i].Name, NationalId.Complete($"4000000{i:00}"), $"555000020{i}", default);
            var user = await registry.EnsureUser(person, default);
            var role = await db.Roles.FirstAsync(r => r.Key == staff[i].Role);
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, AssignedAt = time });
        }
        await db.SaveChangesAsync();
    }
}

/// <summary>Yalnızca Development: demo fiyatlar ve birkaç örnek cari kayıt (süt alacağı, kesinti). Tekrar çalıştırılırsa yeniden eklemez.</summary>
internal static class DemoLedgerSeed
{
    public static async Task Run(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var ledger = sp.GetRequiredService<Modules.Ledger.Services.ILedger>();
        var time = sp.GetRequiredService<TimeProvider>().GetUtcNow();
        if (await db.LedgerEntries.AnyAsync(e => e.Description != null && e.Description.StartsWith("DEMO:"))) return;

        var milk = await db.PriceItems.FirstAsync(i => i.Code == "milk");
        var feed = await db.PriceItems.FirstOrDefaultAsync(i => i.Code == "yem-cuval");
        if (feed is null)
        {
            feed = new Modules.Prices.Domain.PriceItem
            {
                Id = Guid.CreateVersion7(), Code = "yem-cuval", Name = "Süt yemi (çuval)", Unit = Modules.Ledger.Domain.LedgerUnit.Bag,
                Module = Modules.Ledger.Domain.LedgerSources.Feed, CreatedAt = time,
            };
            db.PriceItems.Add(feed);
        }
        var today = Common.TurkeyTime.ToLocalDate(time);
        var from = Common.TurkeyTime.StartOfDay(today);
        if (!await db.PriceVersions.AnyAsync(v => v.PriceItemId == milk.Id))
            db.PriceVersions.Add(new Modules.Prices.Domain.PriceVersion { Id = Guid.CreateVersion7(), PriceItemId = milk.Id, ValidFrom = from.AddDays(-60), Price = 17.50m, Note = "DEMO", CreatedAt = time });
        if (!await db.PriceVersions.AnyAsync(v => v.PriceItemId == milk.Id && v.ValidFrom == from.AddDays(-20)))
            db.PriceVersions.Add(new Modules.Prices.Domain.PriceVersion { Id = Guid.CreateVersion7(), PriceItemId = milk.Id, ValidFrom = from.AddDays(-20), Price = 18.50m, Note = "DEMO", CreatedAt = time });
        if (!await db.PriceVersions.AnyAsync(v => v.PriceItemId == feed.Id))
            db.PriceVersions.Add(new Modules.Prices.Domain.PriceVersion { Id = Guid.CreateVersion7(), PriceItemId = feed.Id, ValidFrom = from.AddDays(-60), Price = 640m, Note = "DEMO", CreatedAt = time });
        await db.SaveChangesAsync();

        var households = await db.Households.Where(h => h.MemberNo.StartsWith("DEMO-")).OrderBy(h => h.MemberNo).Take(3).ToListAsync();
        var i = 0;
        foreach (var h in households)
        {
            i++;
            var kg = 400m * i;
            await ledger.Append(Modules.Ledger.Services.LedgerAppendRequest.ForQuantity(h.Id, Modules.Ledger.Domain.LedgerDirection.Credit,
                Modules.Ledger.Domain.LedgerCategory.MilkEarning, Modules.Ledger.Domain.LedgerUnit.Kg, kg, 18.50m,
                Modules.Ledger.Domain.LedgerSources.Milk, Guid.CreateVersion7(), description: "DEMO: süt alacağı"), default);
            await ledger.Append(Modules.Ledger.Services.LedgerAppendRequest.ForQuantity(h.Id, Modules.Ledger.Domain.LedgerDirection.Debit,
                Modules.Ledger.Domain.LedgerCategory.ModuleCharge, Modules.Ledger.Domain.LedgerUnit.Bag, 2 * i, 640m,
                Modules.Ledger.Domain.LedgerSources.Feed, Guid.CreateVersion7(), description: "DEMO: yem kesintisi"), default);
        }
    }
}

/// <summary>
/// Yalnızca Development: bir demo güzergah (DEMO-001..003), Demo Süt Toplayıcı ataması ve birkaç günlük örnek süt kaydı.
/// Kayıtlar gerçek süt çekirdeğinden (<see cref="Modules.Milk.Services.IMilkRecorder"/>) geçer; bu yüzden cari kayıtlarla tutarlıdır.
/// Tekrar çalıştırılırsa yeniden eklemez.
/// </summary>
internal static class DemoMilkSeed
{
    public const string RouteName = "Demo Güzergah";

    public static async Task Run(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var time = sp.GetRequiredService<TimeProvider>().GetUtcNow();
        if (await db.MilkRoutes.AnyAsync(r => r.Name == RouteName)) return;

        var collector = await db.Users.Where(u => u.Person.FullName == "Demo Süt Toplayıcı").FirstOrDefaultAsync();
        var households = await db.Households.Where(h => h.MemberNo.StartsWith("DEMO-")).OrderBy(h => h.MemberNo).Take(3).ToListAsync();
        if (collector is null || households.Count == 0) return;

        var route = new Modules.Milk.Domain.MilkRoute { Id = Guid.CreateVersion7(), Name = RouteName, IsActive = true, CreatedAt = time };
        db.MilkRoutes.Add(route);
        db.MilkRouteCollectors.Add(new Modules.Milk.Domain.MilkRouteCollector { RouteId = route.Id, UserId = collector.Id });
        for (var i = 0; i < households.Count; i++)
            db.MilkRouteHouseholds.Add(new Modules.Milk.Domain.MilkRouteHousehold { RouteId = route.Id, HouseholdId = households[i].Id, SortOrder = i + 1 });
        await db.SaveChangesAsync();

        // Dönem sınırına (ilk dönem bugünün dönemidir) uyan son birkaç gün; fiyat DemoLedgerSeed'den gelir.
        var periods = sp.GetRequiredService<Modules.Ledger.Services.IPeriodService>();
        var recorder = sp.GetRequiredService<Modules.Milk.Services.IMilkRecorder>();
        var today = Common.TurkeyTime.ToLocalDate(time);
        var period = await periods.EnsureForDate(today, default);
        var firstDay = today.AddDays(-3) < period.StartDate ? period.StartDate : today.AddDays(-3);
        for (var day = firstDay; day <= today; day = day.AddDays(1))
        {
            for (var h = 0; h < households.Count; h++)
            {
                foreach (var session in new[] { Modules.Milk.Domain.MilkSession.Morning, Modules.Milk.Domain.MilkSession.Evening })
                {
                    if (day == today && session == Modules.Milk.Domain.MilkSession.Evening) continue; // bugünün akşamı henüz yok
                    var kg = 18m + h * 6m + (day.DayNumber % 5) * 1.5m + (session == Modules.Milk.Domain.MilkSession.Evening ? 2.5m : 0m);
                    await recorder.Record(new Modules.Milk.Services.MilkRecordInput(Guid.CreateVersion7(), households[h].Id, day, session, kg,
                        Common.TurkeyTime.StartOfDay(day).AddHours(session == Modules.Milk.Domain.MilkSession.Morning ? 6.5 : 18.5) is var at && at <= time ? at : time,
                        Modules.Milk.Domain.MilkSource.Manual, null), collector.Id, default);
                }
            }
        }
    }
}
