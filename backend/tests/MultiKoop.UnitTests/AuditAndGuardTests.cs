using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.UnitTests;

public class AuditCollectorTests
{
    private static AppDbContext NewDb(AuditCollector collector) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=unused").UseSnakeCaseNamingConvention().Options, collector);

    [Fact]
    public void Added_person_never_records_national_id_and_personal_fields_only_say_changed()
    {
        var collector = new AuditCollector();
        using var db = NewDb(collector);
        db.Persons.Add(new Person
        {
            Id = Guid.NewGuid(), FullName = "Gizli Kişi", Phone = "+905551112233",
            NationalIdEncrypted = "ENCRYPTEDVALUE", NationalIdHash = "HASHVALUE", CreatedAt = DateTimeOffset.UtcNow,
        });
        collector.Capture(db.ChangeTracker);

        var json = JsonSerializer.Serialize(collector.Changes);
        Assert.DoesNotContain("ENCRYPTEDVALUE", json);
        Assert.DoesNotContain("HASHVALUE", json);
        Assert.DoesNotContain("NationalId", json);
        Assert.DoesNotContain("Gizli Kişi", json);
        Assert.DoesNotContain("+905551112233", json);
        var change = Assert.Single(collector.Changes);
        Assert.Equal("Added", change.State);
        Assert.Contains("FullName", change.PersonalFieldsChanged);
        Assert.Contains("Phone", change.PersonalFieldsChanged);
    }

    [Fact]
    public void Modified_non_personal_field_records_old_and_new_and_unchanged_fields_are_skipped()
    {
        var collector = new AuditCollector();
        using var db = NewDb(collector);
        var h = new Household { Id = Guid.NewGuid(), MemberNo = "A1", DisplayName = "X", CreatedAt = DateTimeOffset.UtcNow };
        db.Attach(h);
        h.NotificationChannel = NotificationChannel.Sms;
        h.DisplayName = "Y";
        collector.Capture(db.ChangeTracker);

        var change = Assert.Single(collector.Changes);
        var field = Assert.Single(change.Fields);
        Assert.Equal("NotificationChannel", field.Field);
        Assert.Equal(NotificationChannel.App, field.Old);
        Assert.Equal(NotificationChannel.Sms, field.New);
        Assert.Equal(["DisplayName"], change.PersonalFieldsChanged); // ad: değer yok, yalnızca "değişti"
    }

    [Fact]
    public void Audit_log_entries_are_never_collected()
    {
        var collector = new AuditCollector();
        using var db = NewDb(collector);
        db.AuditLogs.Add(new AuditLog { Id = Guid.NewGuid(), Operation = "x" });
        collector.Capture(db.ChangeTracker);
        Assert.Empty(collector.Changes);
    }
}

public class SecurityStartupGuardTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "t";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static string Key(char c) => Convert.ToBase64String(Enumerable.Repeat((byte)c, 32).ToArray());

    private static IConfiguration Config(Dictionary<string, string?> extra, bool keys = true)
    {
        var d = new Dictionary<string, string?>();
        if (keys)
        {
            d["NationalId:EncryptionKey"] = Key('a'); d["NationalId:HashKey"] = Key('b'); d["Jwt:SigningKey"] = Key('c');
        }
        foreach (var (k, v) in extra) d[k] = v;
        return new ConfigurationBuilder().AddInMemoryCollection(d).Build();
    }

    [Theory]
    [InlineData("NationalId:EncryptionKey")]
    [InlineData("NationalId:HashKey")]
    [InlineData("Jwt:SigningKey")]
    public void Production_without_any_key_fails_at_startup(string missing)
    {
        var config = Config(new() { [missing] = null });
        var ex = Assert.Throws<InvalidOperationException>(() => StartupGuards.EnsureSecurityConfiguration(config, new Env("Production")));
        Assert.Contains(missing, ex.Message);
    }

    [Fact]
    public void Production_with_all_keys_passes() => StartupGuards.EnsureSecurityConfiguration(Config([]), new Env("Production"));

    [Fact]
    public void Production_with_short_key_fails() =>
        Assert.Throws<InvalidOperationException>(() =>
            StartupGuards.EnsureSecurityConfiguration(Config(new() { ["Jwt:SigningKey"] = "AAAA" }), new Env("Production")));

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public void Demo_seed_cannot_be_enabled_outside_development(string env)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            StartupGuards.EnsureSecurityConfiguration(Config(new() { ["Seed:Demo:Enabled"] = "true" }), new Env(env)));
        Assert.Contains("Seed:Demo", ex.Message);
    }

    [Fact]
    public void Development_may_enable_demo_seed_without_explicit_keys() =>
        StartupGuards.EnsureSecurityConfiguration(Config(new() { ["Seed:Demo:Enabled"] = "true" }, keys: false), new Env("Development"));
}
