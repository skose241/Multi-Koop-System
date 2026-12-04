using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Persistence;

namespace MultiKoop.UnitTests;

public class ModelRulesTests
{
    public class WithDecimal { public int Id { get; set; } public decimal Amount { get; set; } public decimal? Extra { get; set; } }
    public class WithDouble { public int Id { get; set; } public double Weight { get; set; } }
    public class WithNullableFloat { public int Id { get; set; } public float? Ratio { get; set; } }

    private sealed class TestContext<T>(bool check) : DbContext where T : class
    {
        protected override void OnConfiguring(DbContextOptionsBuilder b) => b.UseNpgsql("Host=unused");
        protected override void ConfigureConventions(ModelConfigurationBuilder b) => ModelRules.ApplyConventions(b);
        protected override void OnModelCreating(ModelBuilder mb)
        {
            mb.Entity<T>();
            if (check) ModelRules.EnsureNoFloatingPoint(mb.Model);
        }
    }

    [Fact]
    public void Decimal_properties_default_to_numeric_18_2()
    {
        using var ctx = new TestContext<WithDecimal>(true);
        var entity = ctx.Model.FindEntityType(typeof(WithDecimal))!;
        foreach (var name in new[] { nameof(WithDecimal.Amount), nameof(WithDecimal.Extra) })
        {
            var p = entity.FindProperty(name)!;
            Assert.Equal(18, p.GetPrecision());
            Assert.Equal(2, p.GetScale());
        }
    }

    [Fact]
    public void Double_property_throws_on_model_creation()
    {
        using var ctx = new TestContext<WithDouble>(true);
        var ex = Assert.Throws<InvalidOperationException>(() => ctx.Model);
        Assert.Contains("float/double", ex.ToString());
    }

    [Fact]
    public void Nullable_float_property_throws_on_model_creation()
    {
        using var ctx = new TestContext<WithNullableFloat>(true);
        Assert.Throws<InvalidOperationException>(() => ctx.Model);
    }

    [Fact]
    public void AppDbContext_model_builds()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=unused").Options;
        using var ctx = new AppDbContext(options);
        Assert.NotNull(ctx.Model);
    }
}
