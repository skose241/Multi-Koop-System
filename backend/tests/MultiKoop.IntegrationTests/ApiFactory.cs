using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // ortak test veritabanı; başlangıç işleri (seed) yarışmasın

namespace MultiKoop.IntegrationTests;

/// <summary>Gerçek PostgreSQL ile çalışan uygulama. JWT'yi test yardımcısı üretir (giriş akışları Faz 1B).</summary>
public sealed class ApiFactory(Dictionary<string, string?>? extraSettings = null) : WebApplicationFactory<Program>
{
    public static readonly string EncryptionKey = Convert.ToBase64String(Enumerable.Repeat((byte)'e', 32).ToArray());
    public static readonly string HashKey = Convert.ToBase64String(Enumerable.Repeat((byte)'h', 32).ToArray());
    public static readonly string JwtKey = Convert.ToBase64String(Enumerable.Repeat((byte)'j', 32).ToArray());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", DbFactAttribute.ConnectionString ?? "Host=unused");
        builder.UseSetting("Initialization:RunInTesting", "true");
        ApplySecuritySettings(builder);
        foreach (var (k, v) in extraSettings ?? []) builder.UseSetting(k, v);
    }

    /// <summary>Testing ortamında güvenlik anahtarları (JWT imza, TC şifreleme/HMAC) test değerleriyle verilir.</summary>
    public static void ApplySecuritySettings(IWebHostBuilder builder)
    {
        builder.UseSetting("NationalId:EncryptionKey", EncryptionKey);
        builder.UseSetting("NationalId:HashKey", HashKey);
        builder.UseSetting("Jwt:SigningKey", JwtKey);
    }

    public async Task<TResult> WithDb<TResult>(Func<AppDbContext, INationalIdProtector, Task<TResult>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<INationalIdProtector>());
    }

    public Task WithDb(Func<AppDbContext, INationalIdProtector, Task> work) => WithDb<int>(async (db, p) => { await work(db, p); return 0; });

    public HttpClient ClientFor(Guid userId)
    {
        var client = CreateClient();
        var token = Services.GetRequiredService<IJwtTokenService>().CreateAccessToken(userId, out _);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // ---- Test verisi (her çağrı benzersiz TC/telefon/üye no üretir) ----
    private static readonly Random Rng = new();
    public static string NewTc() { lock (Rng) return NationalId.Complete($"{Rng.Next(1, 10)}{Rng.Next(0, 100_000_000):00000000}"); }
    public static string NewPhone() { lock (Rng) return $"5{Rng.Next(0, 1_000_000_000):000000000}"; }
    public static string NewMemberNo() { lock (Rng) return $"T{Rng.Next(0, 100_000_000):00000000}{Rng.Next(0, 1000):000}"; }

    public sealed record TestUser(Guid UserId, Guid PersonId, string Tc, string Phone, Guid? HouseholdId);

    /// <summary>Verilen rol anahtarlarına sahip kullanıcı; isteğe bağlı olarak yeni bir haneye sorumlu.</summary>
    public Task<TestUser> CreateUser(string[] roleKeys, bool withHousehold = false, UserStatus status = UserStatus.Active) =>
        WithDb(async (db, protector) =>
        {
            var tc = NewTc(); var phone = NewPhone();
            PhoneNumber.TryNormalize(phone, out var normalized);
            var now = DateTimeOffset.UtcNow;
            var person = new Person { Id = Guid.CreateVersion7(), FullName = "Test Kişi", NationalIdEncrypted = protector.Encrypt(tc), NationalIdHash = protector.Hash(tc), Phone = normalized, CreatedAt = now };
            var user = new User { Id = Guid.CreateVersion7(), PersonId = person.Id, Status = status, CreatedAt = now };
            db.Persons.Add(person);
            db.Users.Add(user);
            foreach (var key in roleKeys)
            {
                var roleId = await db.Roles.Where(r => r.Key == key).Select(r => r.Id).SingleAsync();
                db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = roleId, AssignedAt = now });
            }
            Guid? householdId = null;
            if (withHousehold)
            {
                var h = new Household { Id = Guid.CreateVersion7(), MemberNo = NewMemberNo(), DisplayName = "Test Hane", CreatedAt = now };
                db.Households.Add(h);
                db.HouseholdResponsibles.Add(new HouseholdResponsible { Id = Guid.CreateVersion7(), HouseholdId = h.Id, PersonId = person.Id, ValidFrom = now });
                householdId = h.Id;
            }
            await db.SaveChangesAsync();
            return new TestUser(user.Id, person.Id, tc, phone, householdId);
        });

    public Task<Guid> RoleId(string key) => WithDb((db, _) => db.Roles.Where(r => r.Key == key).Select(r => r.Id).SingleAsync());
}
