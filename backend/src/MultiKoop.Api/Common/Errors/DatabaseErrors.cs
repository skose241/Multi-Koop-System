using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MultiKoop.Api.Common.Errors;

/// <summary>
/// Veritabanı kısıt ihlallerini istemciye anlamlı hataya çevirir. Eşzamanlı isteklerde "önce kontrol, sonra ekle" yarışı
/// tekillik kısıtında yakalanır: 500 yerine 409 (conflict). Mesajlar GENEL'dir; PostgreSQL'in anahtar değeri taşıyan
/// <c>Detail</c> metni (kişisel veri içerebilir) hiçbir yerde kullanılmaz ve bağlantıya "Include Error Detail" eklenmez.
/// </summary>
public static class DatabaseErrors
{
    /// <summary>Kısıt adı -> genel Türkçe mesaj (ad parçası eşleşmesi; EF snake_case adlandırması).</summary>
    private static readonly (string Fragment, string Message)[] Messages =
    [
        ("households_member_no", "Bu üye numarası zaten kayıtlı."),
        ("persons_phone", "Bu telefon numarası başka bir kişiye kayıtlı."),
        ("persons_national_id_hash", "Bu TC kimlik numarası zaten kayıtlı."),
        ("household_responsibles_active_household", "Bu hane için zaten aktif bir sorumlu var."),
        ("household_responsibles_active_person", "Bu kişi başka bir hanenin sorumlusu."),
        ("users_person_id", "Bu kişinin zaten bir kullanıcı hesabı var."),
        ("ix_roles_key", "Aynı anahtarlı bir rol zaten var."),
        ("ix_roles_name", "Aynı adlı bir rol zaten var."),
    ];

    private const string Fallback = "Kayıt çakışması: aynı bilgilerle başka bir kayıt zaten var. İşlemi yenileyip tekrar deneyin.";

    public static PostgresException? FindUniqueViolation(Exception ex)
    {
        if (ex is not (DbUpdateException or PostgresException)) return null;
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg) return pg;
        return null;
    }

    public static bool IsUniqueViolation(Exception ex) => FindUniqueViolation(ex) is not null;

    /// <summary>Tekillik ihlaliyse 409 ApiException'a çevirir; değilse null.</summary>
    public static ApiException? ToConflict(Exception ex)
    {
        if (FindUniqueViolation(ex) is not { } pg) return null;
        var constraint = pg.ConstraintName ?? "";
        var message = Messages.FirstOrDefault(m => constraint.Contains(m.Fragment, StringComparison.Ordinal)).Message ?? Fallback;
        return new ApiException(ApiErrorCodes.Conflict, message, StatusCodes.Status409Conflict);
    }

    /// <summary>Loga yazılabilecek güvenli tanım (yalnızca kısıt adı; değer yok).</summary>
    public static string ConstraintOf(Exception ex) => FindUniqueViolation(ex)?.ConstraintName ?? "?";
}
