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
    /// <summary>Veresiye (Faz 6): aynı hanede aynı fiş no ile iptal edilmemiş başka bir satış var (çift giriş engeli).</summary>
    public const string ReceiptNoExists = "receipt_no_exists";
    /// <summary>Veresiye: tarih, izin verilen geriye dönük gün sayısından eski.</summary>
    public const string ShopBackdateLimit = "shop_backdate_limit";
    /// <summary>Avans: hanenin zaten açık (beklemede/onaylı) bir avans talebi var.</summary>
    public const string AdvanceOpenExists = "advance_open_exists";
    /// <summary>Avans: talep bu işlem için uygun durumda değil (örn. zaten ödenmiş, iptal edilmiş).</summary>
    public const string AdvanceInvalidState = "advance_invalid_state";
    /// <summary>Avans: onaylı avansın ödeme süresi doldu.</summary>
    public const string AdvanceExpired = "advance_expired";
    /// <summary>Kasa: açık kasa günü yok (avans ödemesi / hareket / kapanış için gün açılmalı).</summary>
    public const string CashDayNotOpen = "cash_day_not_open";
    /// <summary>Açık kasa günü bugüne ait değil: önce önceki gün kapatılmalı.</summary>
    public const string CashDayStale = "cash_day_stale";
    /// <summary>Elle çıkış beklenen nakitten büyük.</summary>
    public const string CashInsufficient = "cash_insufficient";
    /// <summary>Kasa: zaten açık bir kasa günü var (tek fiziksel kasa).</summary>
    public const string CashDayAlreadyOpen = "cash_day_already_open";
    /// <summary>Kasa: hareketler yalnızca eklenir; kapanan kasa günü değiştirilemez (MKP15-MKP16).</summary>
    public const string CashImmutable = "cash_immutable";
    /// <summary>Rezervasyon (Faz 8): aynı kaynakta saat dolu (Beklemede/Onaylı bir rezervasyonla çakışma; DB exclusion constraint).</summary>
    public const string ReservationConflict = "reservation_conflict";
    /// <summary>Makine: atanan operatörün aynı saatte başka onaylı işi var.</summary>
    public const string OperatorConflict = "operator_conflict";
    /// <summary>Rezervasyon süresi tek seferlik üst sınırı aşıyor (çalışan gerekçeyle aşabilir: yanıtta canOverride).</summary>
    public const string ReservationMaxDuration = "reservation_max_duration";
    /// <summary>Aynı hane + aynı kaynak için iki rezervasyon arası en az süre sağlanmıyor (çalışan gerekçeyle aşabilir).</summary>
    public const string ReservationMinGap = "reservation_min_gap";
    /// <summary>Rezervasyon saati geçersiz (yarım saat adımı, en az 1 saat, geçmiş, en çok N gün ileri).</summary>
    public const string ReservationInvalidTime = "reservation_invalid_time";
    public const string ReservationInvalidState = "reservation_invalid_state";
    /// <summary>Talep başlama saatine kadar onaylanmadığı için düştü.</summary>
    public const string ReservationExpired = "reservation_expired";
    /// <summary>Çiftçi onaylı rezervasyonu başlangıca çok az kala iptal edemez.</summary>
    public const string ReservationCancelWindow = "reservation_cancel_window";
    /// <summary>Kuyunun havuzunda su yok: yeni talep ve onay yapılamaz.</summary>
    public const string WaterUnavailable = "water_unavailable";
    public const string ResourceInactive = "resource_inactive";
    /// <summary>Makine işi onaylanırken operatör seçilmeli / operatör uygun değil.</summary>
    public const string OperatorRequired = "operator_required";
    /// <summary>Rezervasyon henüz başlamadı (kullanım girilemez / kullanılmadı işaretlenemez).</summary>
    public const string ReservationNotStarted = "reservation_not_started";
    /// <summary>Gerçekleşen kullanım değeri geçersiz (adım, süre, gelecekte bitiş).</summary>
    public const string ReservationInvalidUsage = "reservation_invalid_usage";
    /// <summary>Hane aynı makinede izin verilen açık iş sayısını aşıyor (çalışan gerekçeyle aşabilir).</summary>
    public const string ReservationOpenLimit = "reservation_open_limit";
    public const string InternalError = "internal_error";
}
