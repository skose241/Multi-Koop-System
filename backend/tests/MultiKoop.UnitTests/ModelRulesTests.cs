using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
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

    public class Inner { public double Raw { get; set; } }
    public class Mid { public Inner In { get; set; } = new(); }
    public class Plain { public int Id { get; set; } public decimal Ok { get; set; } }
    public class Money { public decimal V { get; set; } }
    public class ConvertedByType { public int Id { get; set; } public decimal Amount { get; set; } }
    public class ConvertedByInstance { public int Id { get; set; } public decimal Amount { get; set; } }
    public class ConvertedByGeneric { public int Id { get; set; } public decimal Amount { get; set; } }
    public class DecimalAsDoubleColumn { public int Id { get; set; } public decimal Amount { get; set; } }
    public class WithComplex { public int Id { get; set; } public Mid Nested { get; set; } = new(); }
    public class WithComplexColumn { public int Id { get; set; } public Money M { get; set; } = new(); }

    public sealed class DecimalToDoubleConverter() : ValueConverter<decimal, double>(v => (double)v, v => (decimal)v);

    private sealed class CustomContext<T>(Action<ModelBuilder> configure) : DbContext where T : class
    {
        protected override void OnConfiguring(DbContextOptionsBuilder b) => b.UseNpgsql("Host=unused");
        protected override void OnModelCreating(ModelBuilder mb)
        {
            mb.Entity<T>();
            configure(mb);
            ModelRules.EnsureNoFloatingPoint(mb.Model);
        }
    }

    private static void AssertRejected<T>(Action<ModelBuilder> configure) where T : class
    {
        using var ctx = new CustomContext<T>(configure);
        var ex = Assert.Throws<InvalidOperationException>(() => ctx.Model);
        Assert.Contains("float/double", ex.ToString());
    }

    [Fact]
    public void Provider_type_via_HasConversion_type_is_rejected() =>
        AssertRejected<ConvertedByType>(mb => mb.Entity<ConvertedByType>().Property(x => x.Amount).HasConversion<double>());

    [Fact]
    public void Provider_type_via_converter_instance_is_rejected() =>
        AssertRejected<ConvertedByInstance>(mb => mb.Entity<ConvertedByInstance>().Property(x => x.Amount)
            .HasConversion(new DecimalToDoubleConverter()));

    [Fact]
    public void Provider_type_via_converter_generic_type_is_rejected() =>
        AssertRejected<ConvertedByGeneric>(mb => mb.Entity<ConvertedByGeneric>().Property(x => x.Amount)
            .HasConversion<DecimalToDoubleConverter>());

    [Theory]
    [InlineData("real")]
    [InlineData("float4")]
    [InlineData("float8")]
    [InlineData("double precision")]
    [InlineData("DOUBLE PRECISION")]
    [InlineData("float(24)")]
    [InlineData("float (53)")]
    public void Explicit_floating_column_type_is_rejected(string columnType) =>
        AssertRejected<DecimalAsDoubleColumn>(mb => mb.Entity<DecimalAsDoubleColumn>().Property(x => x.Amount)
            .HasColumnType(columnType));

    [Fact]
    public void Explicit_numeric_column_type_is_accepted()
    {
        using var ctx = new CustomContext<DecimalAsDoubleColumn>(mb => mb.Entity<DecimalAsDoubleColumn>()
            .Property(x => x.Amount).HasColumnType("numeric(18,4)"));
        Assert.NotNull(ctx.Model);
    }

    [Fact]
    public void Float_inside_nested_complex_property_is_rejected() =>
        AssertRejected<WithComplex>(mb => mb.Entity<WithComplex>().ComplexProperty(x => x.Nested));

    [Fact]
    public void Floating_column_type_inside_complex_property_is_rejected() =>
        AssertRejected<WithComplexColumn>(mb => mb.Entity<WithComplexColumn>().ComplexProperty(x => x.M,
            c => c.Property(m => m.V).HasColumnType("float8")));

    [Fact]
    public void Plain_decimal_model_is_accepted()
    {
        using var ctx = new CustomContext<Plain>(_ => { });
        Assert.NotNull(ctx.Model);
    }

    [Fact]
    public void AppDbContext_model_builds()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=unused").Options;
        using var ctx = new AppDbContext(options);
        Assert.NotNull(ctx.Model);
    }
}
