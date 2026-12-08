namespace MultiKoop.Api.Common.Security;

/// <summary>
/// KVKK: kişisel alan. Audit kaydında değeri yazılmaz, yalnızca "değişti" bilgisi yazılır.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class PersonalDataAttribute : Attribute;

/// <summary>KVKK: alan audit kaydına hiç girmez (ne değer ne "değişti" bilgisi). TC ve özeti, gizli anahtar/hash alanları için.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditIgnoreAttribute : Attribute;
