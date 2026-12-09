using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Milk.Domain;

internal sealed class MilkRecordConfiguration : IEntityTypeConfiguration<MilkRecord>
{
    public void Configure(EntityTypeBuilder<MilkRecord> b)
    {
        b.ToTable("milk_records", t =>
        {
            t.HasCheckConstraint("ck_milk_records_read_kg", "read_kg > 0");
            t.HasCheckConstraint("ck_milk_records_corrected_kg", "corrected_kg IS NULL OR corrected_kg > 0");
        });
        b.HasKey(x => x.Id);
        b.Ignore(x => x.EffectiveKg);
        b.Property(x => x.Session).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.Source).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.ReadKg).HasPrecision(12, 3);
        b.Property(x => x.CorrectedKg).HasPrecision(12, 3);
        b.Property(x => x.DeviceReadingId).HasMaxLength(100);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CollectorUserId).OnDelete(DeleteBehavior.Restrict);
        // Hane + gün + sağım başına TEK kayıt; istemci UUID'si tekil (idempotency).
        b.HasIndex(x => new { x.HouseholdId, x.CollectionDate, x.Session }).IsUnique().HasDatabaseName("ux_milk_records_cell");
        b.HasIndex(x => x.ClientId).IsUnique().HasDatabaseName("ux_milk_records_client");
        b.HasIndex(x => new { x.CollectionDate, x.Session });
        b.HasIndex(x => new { x.CollectorUserId, x.CollectionDate });
    }
}

internal sealed class MilkCorrectionConfiguration : IEntityTypeConfiguration<MilkCorrection>
{
    public void Configure(EntityTypeBuilder<MilkCorrection> b)
    {
        b.ToTable("milk_corrections", t =>
        {
            t.HasCheckConstraint("ck_milk_corrections_new_kg", "new_kg > 0");
            t.HasCheckConstraint("ck_milk_corrections_old_kg", "old_kg > 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.OldKg).HasPrecision(12, 3);
        b.Property(x => x.NewKg).HasPrecision(12, 3);
        b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
        b.HasOne<MilkRecord>().WithMany().HasForeignKey(x => x.MilkRecordId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CorrectedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.MilkRecordId, x.Revision }).IsUnique().HasDatabaseName("ux_milk_corrections_revision");
    }
}

internal sealed class MilkRouteConfiguration : IEntityTypeConfiguration<MilkRoute>
{
    public void Configure(EntityTypeBuilder<MilkRoute> b)
    {
        b.ToTable("milk_routes");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        // Ad tekil (büyük/küçük harf duyarsız denetim handler'da; DB tekilliği son savunma).
        b.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_milk_routes_name");
    }
}

internal sealed class MilkRouteHouseholdConfiguration : IEntityTypeConfiguration<MilkRouteHousehold>
{
    public void Configure(EntityTypeBuilder<MilkRouteHousehold> b)
    {
        b.ToTable("milk_route_households", t => t.HasCheckConstraint("ck_milk_route_households_order", "sort_order >= 1"));
        b.HasKey(x => x.HouseholdId); // hane tekil: en çok bir güzergah
        b.HasIndex(x => x.HouseholdId).IsUnique().HasDatabaseName("ux_milk_route_households_household");
        b.HasIndex(x => new { x.RouteId, x.SortOrder });
        b.HasOne<MilkRoute>().WithMany().HasForeignKey(x => x.RouteId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MilkRouteCollectorConfiguration : IEntityTypeConfiguration<MilkRouteCollector>
{
    public void Configure(EntityTypeBuilder<MilkRouteCollector> b)
    {
        b.ToTable("milk_route_collectors");
        b.HasKey(x => new { x.RouteId, x.UserId });
        b.HasIndex(x => x.UserId);
        b.HasOne<MilkRoute>().WithMany().HasForeignKey(x => x.RouteId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
