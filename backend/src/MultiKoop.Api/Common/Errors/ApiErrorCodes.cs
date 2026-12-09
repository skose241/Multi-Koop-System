namespace MultiKoop.Api.Common.Errors;

/// <summary>Makine tarafından okunabilir hata kodları (ProblemDetails "code" alanı). Tek yerde tutulur.</summary>
public static class ApiErrorCodes
{
    public const string ValidationFailed = "validation_failed";
    public const string NotFound = "not_found";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string Conflict = "conflict";
    public const string BadRequest = "bad_request";
    public const string MethodNotAllowed = "method_not_allowed";
    /// <summary>Kilit (TC+IP / TC geniş) ya da kota nedeniyle geçici ret; kayıtlı/kayıtsız TC için aynıdır.</summary>
    public const string TooManyAttempts = "too_many_attempts";
    /// <summary>Genel istek hızı sınırı (IP başına).</summary>
    public const string TooManyRequests = "too_many_requests";
    /// <summary>OTP kodu hatalı, süresi dolmuş, kullanılmış ya da eşleşen kayıt yok (hepsi için aynı yanıt).</summary>
    public const string InvalidOtp = "invalid_otp";
    /// <summary>Kilitli (kapanmış) döneme kayıt girilemez (Faz 2).</summary>
    public const string PeriodClosed = "period_closed";
    /// <summary>Hakediş taslağı hazırlandıktan sonra defter değişti ya da taslak yeniden hesaplandı; onay için taslak yenilenmeli.</summary>
    public const string StaleSettlementDraft = "stale_settlement_draft";
    /// <summary>Defter yalnızca eklenir (MKP04): güncelleme/silme reddedildi.</summary>
    public const string LedgerImmutable = "ledger_immutable";
    /// <summary>Onaylanmış hakediş değiştirilemez (MKP05).</summary>
    public const string SettlementLocked = "settlement_locked";
    /// <summary>Fiyat geçmişi değiştirilemez; yalnızca henüz yürürlüğe girmemiş sürüm iptal edilir (MKP06).</summary>
    public const string PriceHistoryImmutable = "price_history_immutable";
    /// <summary>Kapanmış dönem yeniden açılamaz/silinemez, tarih aralığı değişmez (MKP07).</summary>
    public const string PeriodImmutable = "period_immutable";
    /// <summary>Aynı hane, gün ve sağım için süt kaydı zaten var (Faz 3); yanıtta mevcut kaydın bilgisi döner.</summary>
    public const string MilkRecordExists = "milk_record_exists";
    /// <summary>Aynı istemci UUID'si farklı veriyle yeniden kullanıldı (Faz 3).</summary>
    public const string ClientIdReused = "client_id_conflict";
    /// <summary>Süt fiyatı tanımlı değil; kayıt cari hesaba yazılamayacağı için reddedildi (Faz 3).</summary>
    public const string PriceNotDefined = "price_not_defined";
    /// <summary>Ölçüm cihazına ulaşılamıyor / bağlı değil (Faz 3).</summary>
    public const string DeviceUnavailable = "device_unavailable";
    /// <summary>Süt kaydının okunan değeri değişmez, kayıt silinmez (MKP08) / düzeltme geçmişi yalnızca eklenir (MKP09).</summary>
    public const string MilkRecordImmutable = "milk_record_immutable";
    /// <summary>Toplayıcı, izin verilen geriye dönük gün sayısından eski tarihli süt kaydı girmeye çalıştı (yalnızca CorrectAny sahibi girebilir).</summary>
    public const string MilkBackdateLimit = "milk_backdate_limit";
    /// <summary>Veteriner (Faz 4): ödeme, açık borcun toplamını aşıyor (fazla ödeme/alacak bakiyesi tutulmaz).</summary>
    public const string VetPaymentExceedsBalance = "vet_payment_exceeds_balance";
    /// <summary>Veteriner: işlem tutarı ödenen tutarın altına düşürülemez ya da ödemesi olan işlem iptal edilemez (önce ödeme geri alınır).</summary>
    public const string VetRecordHasPayments = "vet_record_has_payments";
    /// <summary>Veteriner: iptal edilmiş işlem/ödeme üzerinde işlem yapılamaz.</summary>
    public const string VetCancelled = "vet_cancelled";
    /// <summary>Veteriner geçmişi (fiyat sürümleri, ödeme dağıtımları, düzeltme geçmişi, işlem silme) değiştirilemez (MKP10-MKP13).</summary>
    public const string VetHistoryImmutable = "vet_history_immutable";
    public const string InternalError = "internal_error";
}
