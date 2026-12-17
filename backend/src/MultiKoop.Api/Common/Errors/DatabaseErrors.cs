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
        ("ux_ledger_entries_source", "Bu kaynak kayıt için cari hesap kaydı zaten var."),
        ("ux_ledger_entries_reverses", "Bu kayıt zaten ters çevrilmiş."),
        ("ux_settlement_periods_start", "Bu dönem zaten var."),
        ("ux_settlement_runs_period", "Bu dönemin hakediş taslağı aynı anda başka biri tarafından hazırlandı; yenileyip tekrar deneyin."),
        ("ux_price_versions_item_valid_from", "Bu fiyat kalemi için aynı geçerlilik tarihli bir fiyat zaten var."),
        ("ux_milk_records_cell", "Bu hane için bu gün ve sağımda zaten bir süt kaydı var."),
        ("ux_milk_records_client", "Bu istemci kimliğiyle başka bir süt kaydı zaten var."),
        ("ux_milk_corrections_revision", "Bu süt kaydı aynı anda başka biri tarafından düzeltildi; yenileyip tekrar deneyin."),
        ("ux_milk_routes_name", "Aynı adlı bir güzergah zaten var."),
        ("ux_milk_route_households_household", "Bir hane yalnızca bir güzergahta olabilir."),
        ("ix_price_items_code", "Aynı kodlu bir fiyat kalemi zaten var."),
        ("ux_vet_animals_ear_tag", "Bu küpe numarası zaten kayıtlı."),
        ("ux_vet_animal_ownerships_current", "Hayvanın sahipliği aynı anda başka biri tarafından değiştirildi; yenileyip tekrar deneyin."),
        ("ux_vet_customers_vet_phone", "Bu telefon numarasıyla kayıtlı bir müşteriniz zaten var."),
        ("ux_vet_price_items_vet_kind_name", "Aynı türde aynı adlı bir kalem zaten var."),
        ("ux_vet_records_vet_request", "Bu istek kimliğiyle bir işlem zaten kaydedilmiş."),
        ("ux_vet_payments_vet_request", "Bu istek kimliğiyle bir ödeme zaten kaydedilmiş."),
        ("ux_vet_payment_allocations_pair", "Aynı ödeme aynı işleme iki kez dağıtılamaz."),
        ("ux_vet_record_revisions_revision", "İşlem aynı anda başka biri tarafından düzeltildi; yenileyip tekrar deneyin."),
        ("ux_vet_reminders_record", "Hatırlatma zaten kayıtlı; yenileyip tekrar deneyin."),
        ("ux_credit_sales_client", "Bu istemci kimliğiyle başka bir veresiye satış zaten var."),
        ("ux_credit_sales_receipt", "Bu hanede bu yıl aynı fiş numarasıyla bir veresiye satış zaten var."),
        ("ux_advance_requests_open", "Bu hanenin zaten açık (beklemede ya da onaylı) bir avans talebi var."),
        ("ux_advance_requests_client", "Bu istemci kimliğiyle başka bir avans talebi zaten var."),
        ("ux_reservations_client", "Bu istemci kimliğiyle başka bir rezervasyon talebi zaten var."),
        ("ux_reservation_resources_name", "Bu türde aynı adlı bir kaynak zaten var."),
        ("ux_water_pools_name", "Aynı adlı bir havuz zaten var."),
        ("ux_reservation_corrections_revision", "Rezervasyon aynı anda başka biri tarafından düzeltildi; yenileyip tekrar deneyin."),
        ("ux_cash_days_open", "Zaten açık bir kasa günü var; önce onu kapatın."),
        ("ux_cash_movements_advance", "Bu avans için kasa çıkışı zaten yazılmış (çift ödeme engellendi)."),
        ("ux_cash_movements_client", "Bu istemci kimliğiyle başka bir kasa hareketi zaten var."),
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

    /// <summary>Exclusion constraint ihlali (rezervasyon saat/operatör çakışması; SqlState 23P01).</summary>
    public static PostgresException? FindExclusionViolation(Exception ex)
    {
        if (ex is not (DbUpdateException or PostgresException)) return null;
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation } pg) return pg;
        return null;
    }

    /// <summary>Veritabanı tetikleyicilerinin özel hata kodları (MKP01-MKP07): kod -> (durum, API kodu, genel mesaj).</summary>
    private static readonly Dictionary<string, (int Status, string Code, string Message)> TriggerErrors = new()
    {
        ["MKP01"] = (StatusCodes.Status409Conflict, ApiErrorCodes.PeriodClosed, "Bu tarihin dönemi kilitli; kayıt girilemez. Düzeltme yeni dönemde düzeltme kaydı olarak girilir."),
        ["MKP02"] = (StatusCodes.Status409Conflict, ApiErrorCodes.Conflict, "İlgili dönem bulunamadı; işlemi yenileyip tekrar deneyin."),
        ["MKP03"] = (StatusCodes.Status400BadRequest, ApiErrorCodes.BadRequest, "Kayıt zamanı ilgili dönemin tarih aralığında değil."),
        ["MKP04"] = (StatusCodes.Status409Conflict, ApiErrorCodes.LedgerImmutable, "Cari hesap defteri yalnızca eklenir; düzeltme ters kayıtla yapılır."),
        ["MKP05"] = (StatusCodes.Status409Conflict, ApiErrorCodes.SettlementLocked, "Onaylanmış hakediş değiştirilemez."),
        ["MKP06"] = (StatusCodes.Status409Conflict, ApiErrorCodes.PriceHistoryImmutable, "Fiyat geçmişi değiştirilemez; yalnızca henüz yürürlüğe girmemiş sürüm iptal edilebilir."),
        ["MKP08"] = (StatusCodes.Status409Conflict, ApiErrorCodes.MilkRecordImmutable, "Süt kaydının okunan değeri değiştirilemez ve kayıt silinemez; değişiklik düzeltme ile yapılır."),
        ["MKP09"] = (StatusCodes.Status409Conflict, ApiErrorCodes.MilkRecordImmutable, "Süt düzeltme geçmişi yalnızca eklenir."),
        ["MKP07"] = (StatusCodes.Status409Conflict, ApiErrorCodes.PeriodImmutable, "Kapanmış dönem yeniden açılamaz ya da silinemez; dönem tarih aralığı değiştirilemez."),
        ["MKP10"] = (StatusCodes.Status409Conflict, ApiErrorCodes.VetHistoryImmutable, "Veteriner fiyat geçmişi değiştirilemez; yeni fiyat yeni sürüm olarak eklenir."),
        ["MKP11"] = (StatusCodes.Status409Conflict, ApiErrorCodes.VetHistoryImmutable, "Veteriner ödeme dağıtımı değiştirilemez; ödeme iptal edilerek geri alınır."),
        ["MKP12"] = (StatusCodes.Status409Conflict, ApiErrorCodes.VetHistoryImmutable, "Veteriner ödemesi değiştirilemez ve silinemez; yalnızca bir kez iptal edilebilir."),
        ["MKP13"] = (StatusCodes.Status409Conflict, ApiErrorCodes.VetHistoryImmutable, "Veteriner işlemi silinemez ve düzeltme geçmişi yalnızca eklenir; işlem iptal edilir."),
        ["MKP15"] = (StatusCodes.Status409Conflict, ApiErrorCodes.CashImmutable, "Kasa hareketleri yalnızca eklenir; yanlış giriş ters yönlü yeni hareketle düzeltilir."),
        ["MKP16"] = (StatusCodes.Status409Conflict, ApiErrorCodes.CashImmutable, "Kasa günü kapalı; kapanan kasa günü ve hareketleri değiştirilemez."),
        ["MKP14"] = (StatusCodes.Status409Conflict, ApiErrorCodes.VetPaymentExceedsBalance, "Ödeme dağıtımı işlemin tutarını aşıyor ya da farklı veteriner/müşteriye ait ya da işlem iptal edilmiş; ödenen tutar işlem tutarının altına düşürülemez."),
    };

    public static PostgresException? FindTriggerError(Exception ex)
    {
        if (ex is not (DbUpdateException or PostgresException)) return null;
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is PostgresException pg && TriggerErrors.ContainsKey(pg.SqlState)) return pg;
        return null;
    }

    /// <summary>Beklenen veritabanı reddi mi (tekillik ya da tetikleyici kuralı)? Hata değil, 4xx olarak döner.</summary>
    public static bool IsExpected(Exception ex) => IsUniqueViolation(ex) || FindExclusionViolation(ex) is not null || FindTriggerError(ex) is not null;

    /// <summary>Tekillik ihlali ya da tetikleyici reddiyse uygun 4xx ApiException'a çevirir; değilse null.</summary>
    public static ApiException? ToConflict(Exception ex)
    {
        if (FindTriggerError(ex) is { } trig)
        {
            var t = TriggerErrors[trig.SqlState];
            return new ApiException(t.Code, t.Message, t.Status);
        }
        if (FindExclusionViolation(ex) is { } excl)
        {
            var name = excl.ConstraintName ?? "";
            return name.Contains("ex_reservations_operator_range", StringComparison.Ordinal)
                ? new ApiException(ApiErrorCodes.OperatorConflict, "Seçilen operatörün bu saatte başka bir onaylı işi var.", StatusCodes.Status409Conflict)
                : new ApiException(ApiErrorCodes.ReservationConflict, "Seçilen saat dolu; başka bir rezervasyonla çakışıyor.", StatusCodes.Status409Conflict);
        }
        if (FindUniqueViolation(ex) is not { } pg) return null;
        var constraint = pg.ConstraintName ?? "";
        var message = Messages.FirstOrDefault(m => constraint.Contains(m.Fragment, StringComparison.Ordinal)).Message ?? Fallback;
        // Aynı istek kimliği eşzamanlı ve farklı içerik/müşteriyle gelirse (veteriner işlem/ödeme): istemci kimliği çakışması.
        if (constraint.Contains("ux_vet_records_vet_request", StringComparison.Ordinal) || constraint.Contains("ux_vet_payments_vet_request", StringComparison.Ordinal))
            return new ApiException(ApiErrorCodes.ClientIdReused, "Bu istek kimliği farklı bir işlemle kullanılmış.", StatusCodes.Status409Conflict);
        if (constraint.Contains("ux_reservations_client", StringComparison.Ordinal))
            return new ApiException(ApiErrorCodes.ClientIdReused, "Bu istemci kimliği başka bir kayıtla kullanılmış; yeni bir kimlikle gönderin.", StatusCodes.Status409Conflict);
        if (constraint.Contains("ux_advance_requests_open", StringComparison.Ordinal))
            return new ApiException(ApiErrorCodes.AdvanceOpenExists, message, StatusCodes.Status409Conflict);
        if (constraint.Contains("ux_cash_days_open", StringComparison.Ordinal))
            return new ApiException(ApiErrorCodes.CashDayAlreadyOpen, message, StatusCodes.Status409Conflict);
        if (constraint.Contains("ux_credit_sales_receipt", StringComparison.Ordinal))
            return new ApiException(ApiErrorCodes.ReceiptNoExists, message, StatusCodes.Status409Conflict);
        if (constraint.Contains("ux_credit_sales_client", StringComparison.Ordinal) || constraint.Contains("ux_advance_requests_client", StringComparison.Ordinal)
            || constraint.Contains("ux_cash_movements_client", StringComparison.Ordinal))
            return new ApiException(ApiErrorCodes.ClientIdReused, "Bu istemci kimliği başka bir kayıtla kullanılmış; yeni bir kimlikle gönderin.", StatusCodes.Status409Conflict);
        return new ApiException(ApiErrorCodes.Conflict, message, StatusCodes.Status409Conflict);
    }

    /// <summary>Loga yazılabilecek güvenli tanım (yalnızca kısıt adı; değer yok).</summary>
    public static string ConstraintOf(Exception ex) => FindUniqueViolation(ex)?.ConstraintName ?? "?";
}
