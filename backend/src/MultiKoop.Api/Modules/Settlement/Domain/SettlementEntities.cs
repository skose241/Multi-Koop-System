using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.Api.Modules.Settlement.Domain;

public enum SettlementRunStatus { Draft, Approved }

/// <summary>
/// Bir dönemin hakediş taslağı/sonucu. Muhasebe hazırlar (yeniden hesaplanabilir; her hesapta <see cref="Revision"/> artar),
/// yönetim kurulu onaylar ve dönemi kilitler. Onaylanmış çalıştırma ve satırları veritabanında değiştirilemez.
/// </summary>
public sealed class SettlementRun
{
    public Guid Id { get; set; }
    public Guid PeriodId { get; set; }
    public SettlementRunStatus Status { get; set; }
    public int Revision { get; set; }
    public Guid? PreparedByUserId { get; set; }
    public DateTimeOffset PreparedAt { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public List<SettlementLine> Lines { get; set; } = [];
}

/// <summary>Hane başına hakediş satırı (<see cref="SettlementCalculator"/> çıktısının kaydı).</summary>
public sealed class SettlementLine
{
    public Guid Id { get; set; }
    public Guid RunId { get; set; }
    public Guid HouseholdId { get; set; }
    public decimal CarryIn { get; set; }
    public decimal MilkEarnings { get; set; }
    public decimal Deductions { get; set; }
    public decimal Payouts { get; set; }
    public decimal ClosingBalance { get; set; }
}

internal sealed class SettlementRunConfiguration : IEntityTypeConfiguration<SettlementRun>
{
    public void Configure(EntityTypeBuilder<SettlementRun> b)
    {
        b.ToTable("settlement_runs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.HasOne<SettlementPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.PreparedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.PeriodId).IsUnique().HasDatabaseName("ux_settlement_runs_period");
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SettlementLineConfiguration : IEntityTypeConfiguration<SettlementLine>
{
    public void Configure(EntityTypeBuilder<SettlementLine> b)
    {
        b.ToTable("settlement_lines");
        b.HasKey(x => x.Id);
        b.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RunId, x.HouseholdId }).IsUnique();
    }
}
