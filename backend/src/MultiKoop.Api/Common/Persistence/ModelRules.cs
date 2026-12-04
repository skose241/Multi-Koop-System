using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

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

    private static readonly Regex FloatingColumnType = new(
        @"^\s*(real|float4|float8|float|double\s+precision|float\s*\(\s*\d+\s*\))\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// float/double kullanımı varsa model oluşturma sırasında hata fırlatır. Yakalanan yollar: CLR türü,
    /// sağlayıcı türü (HasConversion / value converter), açık sütun türü (real, float4, float8,
    /// double precision, float(n)); complex property'ler (iç içe dahil) dolaşılır.
    /// </summary>
    public static void EnsureNoFloatingPoint(IReadOnlyModel model)
    {
        foreach (var entityType in model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
                Check(entityType.DisplayName(), property);
            foreach (var complex in entityType.GetComplexProperties())
                CheckComplex(entityType.DisplayName() + "." + complex.Name, complex);
        }
    }

    private static void CheckComplex(string path, IReadOnlyComplexProperty complexProperty)
    {
        foreach (var property in complexProperty.ComplexType.GetProperties())
            Check(path, property);
        foreach (var nested in complexProperty.ComplexType.GetComplexProperties())
            CheckComplex(path + "." + nested.Name, nested);
    }

    private static void Check(string owner, IReadOnlyProperty property)
    {
        var violation = Violation(property);
        if (violation is null) return;
        throw new InvalidOperationException(
            $"{owner}.{property.Name} özelliği {violation}. " +
            "Para/miktar için float/double kullanılamaz; decimal kullanın.");
    }

    private static string? Violation(IReadOnlyProperty property)
    {
        var clr = Unwrap(property.ClrType);
        if (IsFloating(clr)) return $"{clr.Name} türünde (float/double)";

        var provider = Unwrap(property.GetProviderClrType() ?? property.ClrType);
        if (IsFloating(provider)) return $"sağlayıcıya {provider.Name} olarak dönüşüyor (float/double)";

        var converterProvider = property.GetValueConverter()?.ProviderClrType ?? ConverterTypeProvider(property.FindAnnotation("ValueConverterType")?.Value as Type);
        if (converterProvider is not null && IsFloating(Unwrap(converterProvider)))
            return $"value converter ile {converterProvider.Name} olarak saklanıyor (float/double)";

        var columnType = property.FindAnnotation(RelationalAnnotationNames.ColumnType)?.Value as string;
        if (columnType is not null && FloatingColumnType.IsMatch(columnType))
            return $"'{columnType}' sütun türüne eşlenmiş (float/double)";

        return null;
    }

    private static Type? ConverterTypeProvider(Type? converterType)
    {
        for (var t = converterType; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ValueConverter<,>))
                return t.GetGenericArguments()[1];
        return null;
    }

    private static Type Unwrap(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    private static bool IsFloating(Type type) => type == typeof(float) || type == typeof(double);
}
