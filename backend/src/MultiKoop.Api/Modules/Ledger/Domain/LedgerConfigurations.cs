using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Ledger.Domain;

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> b)
    {
        b.ToTable("ledger_entries", t => t.HasCheckConstraint("ck_ledger_entries_amount_positive", "amount > 0"));
        b.HasKey(x => x.Id);
        b.Ignore(x => x.SignedAmount);
        b.Property(x => x.Direction).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(x => x.Category).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.Unit).HasConversion<string>().HasMaxLength(10);
        b.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(10);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.UnitPrice).HasPrecision(18, 4);
        b.Property(x => x.SourceModule).HasMaxLength(30).IsRequired();
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.OnBehalfOfHouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SettlementPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LedgerEntry>().WithMany().HasForeignKey(x => x.ReversesEntryId).OnDelete(DeleteBehavior.Restrict);
        // İdempotency: aynı kaynak modül + kaynak kayıt + tür + revizyon ikinci kez yazılamaz.
        b.HasIndex(x => new { x.SourceModule, x.SourceRecordId, x.Category, x.SourceRevision }).IsUnique().HasDatabaseName("ux_ledger_entries_source");
        // Bir kayıt en çok bir kez ters çevrilir.
        b.HasIndex(x => x.ReversesEntryId).IsUnique().HasFilter("reverses_entry_id IS NOT NULL").HasDatabaseName("ux_ledger_entries_reverses");
        b.HasIndex(x => new { x.HouseholdId, x.PeriodId, x.OccurredAt });
        b.HasIndex(x => x.PeriodId);
    }
}

internal sealed class SettlementPeriodConfiguration : IEntityTypeConfiguration<SettlementPeriod>
{
    public void Configure(EntityTypeBuilder<SettlementPeriod> b)
    {
        b.ToTable("settlement_periods", t => t.HasCheckConstraint("ck_settlement_periods_range", "end_date >= start_date"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(10).IsRequired().IsConcurrencyToken();
        b.HasIndex(x => x.StartDate).IsUnique().HasDatabaseName("ux_settlement_periods_start");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);
        // Çakışmayan dönemler (exclusion constraint) migration'da SQL ile eklenir.
    }
}

internal sealed class PeriodSettingsConfiguration : IEntityTypeConfiguration<PeriodSettings>
{
    public void Configure(EntityTypeBuilder<PeriodSettings> b)
    {
        b.ToTable("period_settings", t => t.HasCheckConstraint("ck_period_settings_start_day", "start_day BETWEEN 1 AND 28"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
