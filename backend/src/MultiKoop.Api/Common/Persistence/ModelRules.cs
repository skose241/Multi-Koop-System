using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace MultiKoop.Api.Common.Persistence;

/// <summary>Model kuralları: para/miktar her zaman decimal; float/double yasak.</summary>
public static class ModelRules
{
    /// <summary>decimal özellikler için varsayılan numeric(18,2). Daha hassas alanlar özelliğe özel ezilir.</summary>
    public static void ApplyConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
        configurationBuilder.Properties<decimal?>().HavePrecision(18, 2);
    }

    /// <summary>float/double özellik varsa model oluşturma sırasında hata fırlatır.</summary>
    public static void EnsureNoFloatingPoint(IReadOnlyModel model)
    {
        foreach (var entityType in model.GetEntityTypes())
        foreach (var property in entityType.GetProperties())
        {
            var clr = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
            if (clr == typeof(float) || clr == typeof(double))
                throw new InvalidOperationException(
                    $"{entityType.DisplayName()}.{property.Name} özelliği {clr.Name} türünde. " +
                    "Para/miktar için float/double kullanılamaz; decimal kullanın.");
        }
    }
}
