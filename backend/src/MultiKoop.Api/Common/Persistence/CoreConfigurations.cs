using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Common.Persistence;

internal sealed class PersonConfiguration : IEntityTypeConfiguration<Person>
{
    public void Configure(EntityTypeBuilder<Person> b)
    {
        b.ToTable("persons");
        b.HasKey(x => x.Id);
        b.Property(x => x.FullName).HasMaxLength(150).IsRequired();
        b.Property(x => x.NationalIdEncrypted).HasMaxLength(200).IsRequired();
        b.Property(x => x.NationalIdHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.Phone).HasMaxLength(13).IsRequired();
        b.HasIndex(x => x.NationalIdHash).IsUnique();
        b.HasIndex(x => x.Phone).IsUnique(); // aynı telefon iki kişide olamaz
    }
}

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.ToTable("users");
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.PinHash).HasMaxLength(200);
        b.HasOne(x => x.Person).WithOne().HasForeignKey<User>(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.PersonId).IsUnique();
        b.HasMany(x => x.Roles).WithOne().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> b)
    {
        b.ToTable("roles");
        b.HasKey(x => x.Id);
        b.Property(x => x.Key).HasMaxLength(50).IsRequired();
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.HasIndex(x => x.Key).IsUnique();
        b.HasIndex(x => x.Name).IsUnique();
        b.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b)
    {
        b.ToTable("role_permissions");
        b.HasKey(x => new { x.RoleId, x.PermissionCode });
        b.Property(x => x.PermissionCode).HasMaxLength(100);
    }
}

internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> b)
    {
        b.ToTable("user_roles");
        b.HasKey(x => new { x.UserId, x.RoleId });
        b.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HouseholdConfiguration : IEntityTypeConfiguration<Household>
{
    public void Configure(EntityTypeBuilder<Household> b)
    {
        b.ToTable("households");
        b.HasKey(x => x.Id);
        b.Property(x => x.MemberNo).HasMaxLength(32).IsRequired();
        b.Property(x => x.DisplayName).HasMaxLength(150).IsRequired();
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.NotificationChannel).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.MemberNo).IsUnique();
    }
}

internal sealed class HouseholdResponsibleConfiguration : IEntityTypeConfiguration<HouseholdResponsible>
{
    public void Configure(EntityTypeBuilder<HouseholdResponsible> b)
    {
        b.ToTable("household_responsibles", t => t.HasCheckConstraint("ck_household_responsibles_range", "valid_to IS NULL OR valid_to > valid_from"));
        b.HasKey(x => x.Id);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        // Hane başına tek aktif sorumlu; kişi aynı anda en fazla bir hanenin sorumlusu.
        b.HasIndex(x => x.HouseholdId).IsUnique().HasFilter("valid_to IS NULL").HasDatabaseName("ux_household_responsibles_active_household");
        b.HasIndex(x => x.PersonId).IsUnique().HasFilter("valid_to IS NULL").HasDatabaseName("ux_household_responsibles_active_person");
    }
}

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("audit_logs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Operation).HasMaxLength(150).IsRequired();
        b.Property(x => x.ErrorCode).HasMaxLength(50);
        b.Property(x => x.Note).HasMaxLength(500);
        b.Property(x => x.Changes).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.Details).HasColumnType("jsonb");
        b.HasIndex(x => x.OccurredAt);
        b.HasIndex(x => x.ActorUserId);
        b.HasIndex(x => x.OnBehalfOfHouseholdId);
    }
}
