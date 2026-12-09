using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using MultiKoop.Api.Common.Security;

namespace MultiKoop.Api.Common.Auditing;

public sealed record FieldChange(string Field, object? Old, object? New);

/// <param name="Changed">KVKK: kişisel alanlar için yalnızca değişen alanın adı (değer yok).</param>
public sealed record EntityChange(string Entity, string Key, string State, IReadOnlyList<FieldChange> Fields, IReadOnlyList<string> PersonalFieldsChanged);

/// <summary>SaveChanges sırasında EF değişiklik takibinden varlık bazında eski/yeni değerleri toplar (istek başına).</summary>
public interface IAuditCollector
{
    IReadOnlyList<EntityChange> Changes { get; }
    void Capture(ChangeTracker tracker);
    void Clear();
    /// <summary>Toplu işlemde kısmi başarı için: savepoint'e dönülen öğenin yakalanmış değişikliklerini (henüz yazılmamış) atmak üzere işaret/geri alma.</summary>
    int Mark();
    void TruncateTo(int mark);
}

public sealed class AuditCollector : IAuditCollector
{
    private readonly List<EntityChange> _changes = [];
    public IReadOnlyList<EntityChange> Changes => _changes;
    public void Clear() => _changes.Clear();
    public int Mark() => _changes.Count;
    public void TruncateTo(int mark) { if (mark >= 0 && mark < _changes.Count) _changes.RemoveRange(mark, _changes.Count - mark); }

    private enum Kind { Normal, Personal, Ignored }
    private static readonly ConcurrentDictionary<IReadOnlyProperty, Kind> Kinds = new();

    private static Kind KindOf(IReadOnlyProperty p) => Kinds.GetOrAdd(p, static prop =>
    {
        var info = prop.PropertyInfo;
        if (info is null) return Kind.Normal;
        if (info.GetCustomAttribute<AuditIgnoreAttribute>() is not null) return Kind.Ignored;
        if (info.GetCustomAttribute<PersonalDataAttribute>() is not null) return Kind.Personal;
        return Kind.Normal;
    });

    public void Capture(ChangeTracker tracker)
    {
        foreach (var entry in tracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (entry.Entity is AuditLog) continue;

            var fields = new List<FieldChange>();
            var personal = new List<string>();
            foreach (var prop in entry.Properties)
            {
                var kind = KindOf(prop.Metadata);
                if (kind == Kind.Ignored) continue;
                object? old = null, @new = null;
                switch (entry.State)
                {
                    case EntityState.Added: @new = prop.CurrentValue; break;
                    case EntityState.Deleted: old = prop.OriginalValue; break;
                    default:
                        if (!prop.IsModified || Equals(prop.OriginalValue, prop.CurrentValue)) continue;
                        old = prop.OriginalValue; @new = prop.CurrentValue; break;
                }
                if (entry.State == EntityState.Added && @new is null) continue;
                if (kind == Kind.Personal) personal.Add(prop.Metadata.Name);
                else fields.Add(new FieldChange(prop.Metadata.Name, old, @new));
            }

            if (entry.State == EntityState.Modified && fields.Count == 0 && personal.Count == 0) continue;
            var key = string.Join("|", entry.Metadata.FindPrimaryKey()!.Properties
                .Select(p => entry.Property(p.Name).CurrentValue?.ToString()));
            _changes.Add(new EntityChange(entry.Metadata.ShortName(), key, entry.State.ToString(), fields, personal));
        }
    }
}

/// <summary>Handler'ın audit kaydına eklemek istediği bağlam (adına yapılan hane, not, kendi talebini onaylama).</summary>
public interface IAuditContext
{
    Guid? OnBehalfOfHouseholdId { get; set; }
    bool IsSelfApproval { get; set; }
    string? Note { get; set; }
    /// <summary>Okunabilir ayrıntı; handler erken doldurursa başarısız (409/403) işlemin kaydında da görünür.</summary>
    AuditDetails? Details { get; set; }
}

public sealed class AuditContext : IAuditContext
{
    public Guid? OnBehalfOfHouseholdId { get; set; }
    public bool IsSelfApproval { get; set; }
    public string? Note { get; set; }
    public AuditDetails? Details { get; set; }
}

/// <summary>Commit sonrası çalışacak işler (örn. izin önbelleğini temizleme: commit'ten önce temizlenirse eski veri geri yüklenebilir).</summary>
public interface IPostCommitActions
{
    void Add(Func<CancellationToken, Task> action);
    IReadOnlyList<Func<CancellationToken, Task>> Drain();
}

public sealed class PostCommitActions : IPostCommitActions
{
    private readonly List<Func<CancellationToken, Task>> _actions = [];
    public void Add(Func<CancellationToken, Task> action) => _actions.Add(action);
    public IReadOnlyList<Func<CancellationToken, Task>> Drain()
    {
        var copy = _actions.ToArray();
        _actions.Clear();
        return copy;
    }
}
