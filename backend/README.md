# Multi-Koop Backend

ASP.NET Core Web API (.NET 10), modüler monolit. Kendi CQRS altyapımız (MediatR yok), EF Core + PostgreSQL.

## Çalıştırma

Önkoşul: .NET SDK 10, PostgreSQL (geliştirme değeri `appsettings.Development.json` içindedir: `localhost:5434`, veritabanı `multikoop`).

```bash
cd backend
dotnet run --project src/MultiKoop.Api --launch-profile http   # http://localhost:5080
curl http://localhost:5080/api/health
```

Development'ta açılışta bekleyen migration'lar otomatik uygulanır; Production'da uygulanmaz: migration dağıtım adımında elle uygulanır (`dotnet ef database update --project src/MultiKoop.Api` veya `dotnet ef migrations script --idempotent` ile üretilen SQL script). Production'da `ConnectionStrings__Default` boşsa uygulama açılışta hata vererek durur. CORS yalnızca Development'ta açıktır (web ve API aynı alan adında, Caddy arkasında). `/openapi/v1.json` yalnızca Development'ta sunulur. Production'da bağlantı metni ortam değişkeniyle verilir: `ConnectionStrings__Default`.

## OpenAPI

Tanım her build'de (`Microsoft.Extensions.ApiDescription.Server` ile, uygulama başlatılarak) `backend/openapi/multikoop.json` dosyasına üretilir ve git'e girer. Hata yanıtları `ApiProblem` şemasıyla (kodlar `ApiErrorCodes` sabitlerinden) tüm uçlara eklenir. Web (Orval) bu dosyadan kod üretir. API'yi değiştirdiyseniz build alıp dosyadaki farkı commit edin.

## Testler

```bash
dotnet test                       # birim testleri; entegrasyon testleri ATLANIR
MULTIKOOP_TEST_DB="Host=localhost;Port=5434;Database=multikoop_test;Username=multikoop;Password=multikoop_dev" dotnet test
```

Entegrasyon testleri gerçek PostgreSQL ister (InMemory kullanılmaz); `MULTIKOOP_TEST_DB` yoksa atlanır. Test veritabanı (`multikoop_test`) önceden oluşturulmuş olmalıdır.

## Migration ekleme

```bash
dotnet ef migrations add <Ad> --project src/MultiKoop.Api -o Common/Persistence/Migrations
```

(`dotnet-ef` aracı gerekir: `dotnet tool install -g dotnet-ef`.)

## Yapı

```
src/MultiKoop.Api/
  Common/Cqrs/          ICommand/IQuery, handler arayüzleri, Dispatcher, decorator'lar
  Common/Errors/        ApiErrorCodes, ProblemDetails eşlemesi
  Common/Persistence/   AppDbContext, model kuralları (decimal numeric(18,2); float/double yasak)
  Modules/<Modül>/      <Modül>Module.cs + Features/<İşlem>/ (komut/sorgu, handler, validator, endpoint)
```

Decorator sırası (dıştan içe): Loglama -> Yetki -> Doğrulama -> Audit (yalnızca komut) -> Handler. Ayrıntı `CqrsServiceCollectionExtensions` içindeki yorumdadır. Loglar istek değerlerini içermez (KVKK).

## Yetki ve audit (Faz 1A)

* Her komut/sorgu tipi erişimini bildirmek zorundadır: `[RequirePermission(a, b)]` (listedekilerden biri yeter), `[AuthenticatedOnly]` veya `[AnonymousAccess]`. **Bildirimi olmayan istek 403 ile reddedilir**; tüm istek tiplerini tarayan birim test bunu korur. Kimlik yoksa 401 (`unauthorized`), izin yoksa 403 (`forbidden`). Rol adıyla kontrol yapılmaz.
* İzin kataloğu: `Modules/Access/Permissions/PermissionCatalog.cs` (`docs/roller-ve-izinler.md` ile birebir; birim test belgeyi okuyup karşılaştırır). Kapsam: `X` = tüm haneler (✅), `X.Own` = yalnızca kendi hanesi (👤; aktif hane sorumlusuna rolsüz verilir), `X.Basic`/`X.Technical` = dipnotlu sınırlı görünüm. Handler'lar `ICurrentUser.ScopeFor(allKod, ownKod)` ile kapsamı uygular.
* İzinler `IPermissionCache` (IMemoryCache) üzerinden okunur; rol izni / kullanıcı rolü / durum / sorumluluk değişince etkilenen kullanıcılar **commit sonrası** temizlenir (`IPostCommitActions`).
* JWT doğrulaması: `Jwt` yapılandırması; belirteç yalnızca `sub` taşır, kullanıcı etkin değilse istek 401. Belirteç üretimi `IJwtTokenService` (Faz 1B giriş akışı kullanacak; testler de bunu kullanır).
* Audit: komutlar `AuditRecorder` ile tek transaction'da çalışır; `audit_logs` tablosu PostgreSQL trigger'ıyla değiştirilemez/silinemez. `[PersonalData]` alanlar için yalnızca "değişti", `[AuditIgnore]` alanlar (TC, özet) hiç yazılmaz. Başarısız komut geri alınır, başarısızlık ayrı kayıtla (`success=false`) yazılır.
* Açılış (`StartupInitializer`): (Development) migration -> eksik rolleri seed (var olan rol ezilmez) -> sistem sahibi mali izin kontrolü (ihlalde açılış durur) -> `Bootstrap:SystemOwner` ile ilk sistem sahibi -> (yalnızca Development, `Seed:Demo:Enabled`) demo veri. Testing ortamında yalnızca `Initialization:RunInTesting=true` ise çalışır.
* Gizli yapılandırma: `NationalId:EncryptionKey`, `NationalId:HashKey`, `Jwt:SigningKey` (base64, 32 bayt). Development değerleri `appsettings.Development.json` içindedir; Production'da yoksa açılış durur. Telefonlar E.164 (`+905XXXXXXXXX`) saklanır (`PhoneNumber` yardımcısı).
* Excel içe aktarma sınırları `Import` bölümünden (`MaxFileBytes`, `MaxUncompressedBytes`, `MaxRows`, `EnforceNationalIdChecksum`).

## Yeni feature ekleme

`Modules/<Modül>/Features/<İşlem>/` altına tek dosyada ya da ayrı dosyalarda: komut/sorgu kaydı (`ICommand<T>`/`IQuery<T>`), handler (`ICommandHandler<,>`/`IQueryHandler<,>`), isteğe bağlı `AbstractValidator<T>` ve endpoint. Handler ve validator'lar otomatik kaydedilir; endpoint'i modülün `Map<Modül>Endpoints` metoduna ekleyin. Uç noktalardan `IDispatcher` üzerinden çağırın. İş kuralı hatası için `ApiException(ApiErrorCodes.X, "Türkçe mesaj", status)` fırlatın.

## Yeni modül ekleme

1. `Modules/<Modül>/<Modül>Module.cs`: `Add<Modül>Module(IServiceCollection)` ve `Map<Modül>Endpoints(IEndpointRouteBuilder)`.
2. `Program.cs`'e iki satır: `builder.Services.Add<Modül>Module();` ve `app.Map<Modül>Endpoints();`.
3. Varlık yapılandırmaları (`IEntityTypeConfiguration<>`) assembly'den otomatik yüklenir; sonra migration ekleyin.

## Cari hesap, fiyatlar ve hakediş (Faz 2)

Modüller: `Modules/Ledger` (defter, dönemler, ters kayıt, açılış bakiyesi), `Modules/Settlement` (hakediş hesabı, taslak/onay, ödeme), `Modules/Prices` (fiyat kalemleri ve geçmişi). Belge: `docs/roller-ve-izinler.md` (Faz 2 tablosu + notlar).

* **Defter (`ledger_entries`)**: yalnızca eklenir; PostgreSQL tetikleyicisi UPDATE/DELETE/TRUNCATE'i reddeder (`MKP04`). Kayıt: hane, `Direction` (Credit = hane alacağı, Debit = hane borcu) + pozitif `Amount` (numeric(18,2)), `Category` (MilkEarning, ModuleCharge, Payout, OpeningBalance, CarryOver), kaynak modül + kaynak kayıt + revizyon, birim/miktar/**birim fiyat snapshot'ı**, işlemi yapan kullanıcı, adına yapılan hane, dönem, açıklama. Veteriner kaynağı kabul edilmez (`LedgerSources` listesinde yok). Diğer modüller **`ILedger`** kullanır: `Append` (idempotent: `SourceModule + SourceRecordId + Category + SourceRevision` tekil; aynı anahtar aynı veriyle gelirse mevcut kaydı döner, farklıysa 409), `AppendMany` (toplu), `Reverse` (ters kayıt: orijinale `ReversesEntryId` ile bağlı, yönü ters, şimdiki açık döneme yazılır; her kayıt bir kez ters çevrilir, ters kayıt/devir kaydı ters çevrilemez). `ILedger` açık bir transaction ister (komutlar zaten audit transaction'ındadır). Satır tutarı `Money.LineAmount(miktar, fiyat)` ile hesaplanır: **kuruş, satır bazında, AwayFromZero, tek yerde** (`Common/Money.cs`); birim/miktar/fiyat verilirse tutar bununla uyuşmak zorundadır. Süt kaydı yönü alacak, kesinti/ödeme yönü borçtur; ters yön yalnızca `Reverse` ile.
* **Dönemler (`settlement_periods`)**: sınırlar oluşturulurken (o anki ayara göre) **sabitlenir**; çakışma `daterange` exclusion constraint ile engellenir. Dönemler tembel ve ardışık oluşur (ilk kayıtta, kapanışta sonraki dönem). Başlangıç günü (1-28) `period_settings` tablosunda (yönetim kurulu; yoksa `Settlement:DefaultPeriodStartDay`, varsayılan 1) ve yalnızca henüz oluşmamış dönemleri etkiler (geçiş dönemi kısa/uzun olabilir: `PeriodCalendar`). Gün sınırları Türkiye saatiyle (`Common/TurkeyTime`), saklama UTC.
* **Bakiye** = hanenin **şimdiki dönemdeki** kayıtlarının net toplamı (önceki dönemden devir, o dönemin ilk kaydıdır; bu yüzden tüm dönemler toplanmaz).
* **Hakediş**: `Modules/Settlement/SettlementCalculator` saf sınıftır (DB/saat yok). Kapanış = süt alacağı - modül kesintileri + devir (devir kaydı + açılış bakiyesi) - dönem içi ödemeler. Yasal kesinti yok. Akış: muhasebe `prepare` (taslak; yeniden hesaplanabilir, `revision` artar) -> yönetim kurulu `approve` (görülen revizyonu onaylar). Onayda: önceki dönemler kapalı olmalı, dönem bitmiş olmalı (Türkiye günü), dönem satırı güncellenerek **kilitlenir**, defter kilitten SONRA yeniden hesaplanır; taslakla farklıysa 409 `stale_settlement_draft` (hiçbir şey değişmez). Sıfır olmayan kapanış (artı da eksi de) sonraki dönemin ilk kaydı olarak devredilir (`CarryOver`, kaynak = hakediş satırı). Onaylı hakediş satırları DB tetikleyicisiyle değiştirilemez.
* **Dönem kilidi ve yarış**: `ledger_entries` BEFORE INSERT tetikleyicisi dönem satırını `FOR SHARE` kilitleyip durumunu ve tarih aralığını doğrular (`MKP01` = kilitli -> 409 `period_closed`); kapanış dönem satırını UPDATE eder, devam eden eklemelerin bitmesini bekler, sonra gelen eklemeler reddedilir. Hiçbir kayıt kilitli döneme kaçamaz (testle korunur).
* **Kilit sırası (deadlock önleme, `AdvisoryLocks.cs` başında da yazılı):** her işlem kilitleri YALNIZCA şu sırayla ve yalnızca ihtiyaç duyduklarını alır: (1) `settlement|dönem` -> (2) `LedgerBulk` -> (3) `PeriodCreation` -> (4) `payout|hane` -> (5) kayıt anahtarı (`ledger|...`, `reverse|...`) -> (6) dönem satırı (onaydaki satır kilidi / ekleme tetikleyicisinin paylaşımlı kilidi). Hakediş onayı (1)-(3)'ü, sonra dönem satırını alır; açılış bakiyesi aktarımı (2)-(3)'ü; ödeme ve ters kayıt (3)-(5)'i. `Reverse` hanenin ödeme kilidini de alır (ters kayıt ile eşzamanlı ödeme sırayla işlenir). Yeni kilit eklerken bu sıraya uyulur (onay + aktarım yarışı testle korunur).
* **Dönem koruma tetikleyicisi (`settlement_periods`, `MKP07` -> 409 `period_immutable`):** kapanmış dönem yeniden açılamaz, `start_date`/`end_date` değişmez, kapalı dönem silinemez.
* **Tetikleyici hata kodları** (`DatabaseErrors`): `MKP01` kilitli dönem (409 `period_closed`), `MKP02` dönem yok (409), `MKP03` kayıt zamanı dönem dışı (400), `MKP04` defter yalnızca eklenir (409 `ledger_immutable`), `MKP05` onaylı hakediş değişmez (409 `settlement_locked`), `MKP06` fiyat geçmişi değişmez (409 `price_history_immutable`), `MKP07` dönem değişmez (409 `period_immutable`).
* **Tutar sınırları:** miktar en fazla 3, birim fiyat en fazla 4 ondalık; miktar <= 1e9, birim fiyat <= 1e6, tutar <= 1e12 (`numeric(18,2)` taşmaz) -> 400.
* **Çiftçi dökümü (kapsam):** `Ledger.View` olmayan (yalnızca `Ledger.ViewOwn`) kullanıcıya ters kayıtların açıklaması genel "Düzeltme kaydı" döner, düzelttiği kaydın kimliği ve tarihi (`reversesEntryId`, `reversesEntryOccurredAt`) görünür; muhasebe gerekçesi ve `actorUserId` (GUID) dönmez, işlemi yapan personelin adı (`actorName`) dönmeye devam eder.
* **Dosya özeti sözleşmesi (K5):** Excel önizlemeleri (üye listesi ve açılış bakiyesi) dosyanın SHA-256 özetini `fileSha256` olarak döner; uygulama uçları aynı dosyayı ve `expectedSha256` form alanını ister. Özet yoksa 400, dosya farklıysa 409 (görülen = yazılan).
* **Ödeme** (`POST /api/settlement/payouts`): bir cari kayıt (Debit, `PaymentMethod` Cash/Bank); tutar hanenin şimdiki dönem ödenecek bakiyesini aşamaz (409); `requestId` ile tekrar güvenlidir. Kısmi ödeme mümkündür.
* **Açılış bakiyesi Excel**: üye listesiyle aynı güvenlik ve esnek başlık bulma; sütunlar `Üye Kodu` + `Önceki Dönem Devir Borcu` (pozitif = hanenin borcu, negatif = alacağı; "1.234,56" biçimi kabul edilir). Önizleme -> uygula (hepsi ya da hiçbiri). Aynı hane için ikinci aktarım engellenir; önceki açılış kaydı ters çevrilirse yeniden aktarılabilir. Kayıtlar şimdiki açık döneme yazılır.
* **Fiyatlar**: `price_items` (kod, birim, modül) + `price_versions` (`ValidFrom` UTC, Türkiye gün başı; üzerine yazılmaz; yeni sürüm **en erken yarın** için girilir, bugün/geçmiş 400; **istisna:** kalemin hiç (iptal edilmemiş) fiyatı yoksa ilk fiyat **bugün** başlayabilir, geçmiş yine 400). DB tetikleyicisi (`MKP06`) UPDATE/DELETE/TRUNCATE'i reddeder; TEK istisna: henüz yürürlüğe girmemiş (`valid_from > now()`) sürüm `POST /api/prices/versions/{id}/void` ile **iptal edilir** (silinmez; `voided_at/voided_by_user_id/void_reason` işaretlenir; yalnızca bu alanlar değişebilir; muhasebe `Prices.Manage`; audit'li; herkese `prices.change_voided` bildirimi). İptal edilen sürüm geçmiş/grafik/price-at/çakışma kontrolünde yok sayılır ve o gün için yeni sürüm girilebilir (kısmi tekil indeks). **Fiyatları görmek için izin yoktur: giriş yapmış herkes görür** (`[AuthenticatedOnly]`; rolü/hanesi olmayan personel dahil). Süt kalemi (`milk`, kg) açılışta oluşturulur. `IPriceCatalog.GetPriceAt(kod, an)` modüller içindir. Fiyat girilince tüm aktif kullanıcılara uygulama içi bildirim (`prices.changed`; kişisel veri yok).
* **Yeni hata kodları**: `period_closed`, `stale_settlement_draft`, `ledger_immutable`, `settlement_locked`, `price_history_immutable`, `period_immutable` (OpenAPI hata şemasında).
* **Yeni izinler**: `Ledger.Entry.Reverse` (muhasebe), `Settlement.PeriodSettings.Manage` (yönetim kurulu), ikisi de mali. `Faz2_CariHesapFiyatHakedis` migration'ı bunları mevcut rollere ekler; **izin önbelleği bellekte olduğundan migration sonrası uygulamayı yeniden başlatın.**
* **Yapılandırma**: `Settlement:DefaultPeriodStartDay` (1-28, varsayılan 1). Dosya sınırları `Import` bölümünden (üye aktarımıyla ortak).
* **Demo (yalnızca Development)**: `DEMO-001..003` haneleri için süt fiyatı geçmişi, yem fiyatı ve birkaç süt alacağı/yem kesintisi kaydı (`DemoCariHesapSeed`).
* **Entegrasyon testleri** defter/dönem tablolarını her testte temizler (tetikleyicileri yalnızca o anlık kapatır); yalnızca test veritabanında çalıştırın.

## Süt takip (Faz 3)

Modül: `Modules/Milk` (`Domain`, `Services`, `Features`, `MilkRules.cs`). Belge: `docs/roller-ve-izinler.md` (Süt tablosu + Faz 3 notları). Uçlar `/api/milk/...` altındadır.

* **Süt kaydı (`milk_records`)**: hane + Türkiye günü + sağım (Morning/Evening) başına TEK kayıt (`ux_milk_records_cell`); `client_id` tekil (`ux_milk_records_client`). Okunan değer (`read_kg`), kaynak (`Device`/`Manual`, cihazdaysa `device_reading_id`), toplayıcı, `is_off_route` (sunucu, kaydı girenin güzergahlarına bakarak belirler), istemci ölçüm zamanı (`measured_at`) ve sunucu yazım zamanı (`created_at`). **Okunan değer ve kimlik alanları DB tetikleyicisiyle (`MKP08`) değişmez, kayıt silinemez.** Miktar `numeric(12,3)` (en çok 3 ondalık), üst sınır `Milk:MaxKgPerSession` (varsayılan 2000 kg/sağım), sıfırdan büyük; tutarı kuruşa yuvarlanınca sıfır olan miktar reddedilir.
* **İdempotency**: aynı UUID + aynı veri (hane/gün/sağım/okunan kg) = mevcut kayıt (200, `alreadyExisted: true`; yeni cari kayıt/bildirim yok); aynı UUID + farklı veri = 409 `client_id_conflict`; aynı hane/gün/sağım için farklı UUID = 409 `milk_record_exists`. İki 409'da da yanıtta `existingRecord` (id, tarih, sağım, kg, `recordedByMe`) bulunur. Gelecek tarih ve gelecekteki ölçüm zamanı (`Milk:ClockSkewMinutes` toleransı) 400; kapalı döneme denk gelen tarih 409 `period_closed`; ilk dönemden önceki tarih 400.
* **Toplu uç (`POST /api/milk/records/batch`)**: en çok `Milk:MaxBatchSize` (200) kayıt; her kayıt ayrı sonuç: `Created` / `AlreadyExisted` / `Conflict` (hücre dolu ya da UUID başka veriyle) / `Error` (`errorCode` + `message`). Her kayıt kendi **savepoint**'inde işlenir (kısmi başarı; kötü kayıt diğerlerini ve transaction'ı düşürmez, audit'e yalnızca başarılı kayıtların değişiklikleri girer). Zarf geçerliyse HTTP 200 döner. İstemci `Created`/`AlreadyExisted` olanları eşitlenmiş sayar; `Conflict` ve `Error` olanları kullanıcıya gösterir.
* **Düzeltme (`POST /api/milk/records/{id}/correct`)**: `newKg` + zorunlu gerekçe (3-300 karakter). Düzeltilmiş değer `corrected_kg`'a yazılır, **her düzeltme `milk_corrections`'a ayrı satırdır** (eski, yeni, düzelten, gerekçe, zaman; yalnızca eklenir, `MKP09`). Kural (saf `MilkCorrectionRules`): `Milk.Record.CorrectAny` (muhasebe) her kaydı dönem kilitlenene kadar; `Milk.Record.CorrectOwn` (toplayıcı) yalnızca KENDİ girdiği kaydı ve yalnızca kaydın **toplama günü** (`CollectionDate` = bugün) **veya sisteme girildiği gün** (`CreatedAt`, Türkiye günü) içinde; her iki durumda da `CollectionDate >= bugün-MaxBackdateDays` olmalı (dünkü kayıt bugün girildiyse bugün düzeltilir, dün girildiyse düzeltilemez, bugün-3 hiç düzeltilemez; muhasebe dönem kilidine kadar düzeltir). `canCorrect` aynı kuralı kullanır. **Geriye dönük kayıt:** `Milk:MaxBackdateDays` (varsayılan 2) — toplayıcı `CollectionDate >= bugün-2` girebilir (sınır günü dahil), daha eskisi 403 `milk_backdate_limit` (toplu gönderimde öğe bazında ayrı hata); yalnızca `Milk.Record.CorrectAny` sahibi (muhasebe) daha eski tarihli kaydı girer — bu yüzden kayıt uçları (`POST records`, `records/batch`) `Milk.Record.Create` **veya** `CorrectAny` ister. Sınır **idempotent tekrardan sonra** denetlenir: yanıtı kaybolan eski kaydın aynı UUID + aynı veriyle tekrarı her zaman `AlreadyExisted` döner. `IsOffRoute` yalnızca CorrectAny sahibi olmayan toplayıcı güzergah dışı kayıt girerse true olur; muhasebenin girdiği kayıt güzergah dışı sayılmaz (giren kişi `collectorName` ile görünür). Pasif haneye kayıt yine girilemez. DB tetikleyicisi (`MKP08`): `corrected_kg`/`last_corrected_at` değişiyorsa `revision` tam +1 artmalı, değişmiyorsa revizyon da sabit kalmalıdır. Kapalı dönemde düzeltme yok (409 `period_closed`). Aynı hücrenin kayıt ve düzeltmeleri hücre kilidiyle sırayla işlenir.
* **Cari yansıma (`ILedger`)**: her kayıt Credit / `MilkEarning` / kg / miktar / **işlem anındaki birim fiyat snapshot'ı** (`IPriceCatalog`, kalem `milk`); kaynak = (`Milk`, kayıt kimliği, revizyon 0). Cari kaydın iş zamanı toplama gününün Türkiye saatiyle 06:00 (sabah) / 18:00 (akşam) olarak SABİTTİR (dönem ve fiyat istemci saatinden bağımsız). **Süt fiyatı tanımlı değilse kayıt reddedilir** (409 `price_not_defined`; en sade ve güvenli yol: ödenmeyen süt sessizce kalmaz; fiyat girilince aynı kayıt tekrar gönderilir). Düzeltmede: önceki cari kaydın tersi (`ILedger.ReverseInSamePeriod`: orijinalin DÖNEMİNE ve iş zamanına yazılır; `Reverse` şimdiki döneme yazardı ve süt düzeltmesinde hakedişi bozardı) + yeni revizyon (`source_revision` = düzeltme sayısı; fiyat **ilk kaydın snapshot'ı** korunur). Ters kayıt çiftçiye "Düzeltme kaydı" görünür, gerekçe yalnızca personele (Faz 2 kuralı). **Süt kaydından doğan cari kayıt cari hesap ekranından ters çevrilemez** (409; süt düzeltmesi kullanılır) — aksi halde süt kaydı ile defter ayrışırdı.
* **Kilit sırası** (`AdvisoryLocks.cs`): 0 güzergah değişikliği (`MilkRoutes`, tek başına) -> 1 `settlement|dönem` -> 2 `LedgerBulk` -> 3 `PeriodCreation` -> **4 `milk|hane|gün|sağım`** -> 5 `payout|hane` -> 6 kayıt anahtarı -> 7 dönem satırı. Süt işleri önce dönemi hazırlar (3), sonra hücre kilidini (4), en sonda defteri (5-7) alır; toplu gönderim dönemleri önce hazırlar ve TÜM hücre kilitlerini sıralı ve birden alır (ters sıralı iki toplu istek kilitlenmez; testli). Dönem kapanışı ile kayıt yarışı Faz 2'nin dönem satırı kilidi/tetikleyicisiyle korunur (kapanış kazanırsa kayıt 409 `period_closed`; kayıt kazanırsa onay `stale_settlement_draft` ile reddedilir; testli).
* **Güzergah seçenekleri**: `GET /api/milk/routes/options` (`Milk.Record.View` veya `Milk.Routes.Manage`) yalnızca `id`, `name`, `isActive` döner (hane/toplayıcı yok). Günlük liste toplamlarında `householdCount` (farklı hane sayısı) vardır.
* **Güzergah**: `milk_routes` (ad, aktif), `milk_route_households` (hane tekil = bir hane en çok bir güzergahta; `sort_order` 1..n), `milk_route_collectors` (bir toplayıcının birden çok güzergahı, bir güzergahın birden çok toplayıcısı olabilir; atanabilir kullanıcı = `Milk.Record.Create` iznine rolüyle sahip aktif kullanıcı). Hane listesi bir kerede SIRALI yazılır (`PUT routes/{id}/households`; liste tamamdır; başka güzergahtaki hane `moveFromOtherRoutes` olmadan 409). Yönetim `Milk.Routes.Manage` (muhasebe). Toplayıcının "bugünkü listem"i (`GET my-route`): yalnızca üye no, ad, sıra ve sabah/akşam kayıt durumu (+kg); TC/telefon yok. Güzergah dışı hane için mevcut hane araması (`GET /api/households?search=`, `Households.View.Basic`: ad + üye no) kullanılır; kayıt `isOffRoute` işaretlenir.
* **Ölçüm cihazı**: `IMilkReadingSource.ReadLatest(householdId, session)` -> `MilkReading(kg, measuredAt, readingId)`; `GET /api/milk/device-reading`. Development/Testing'de `MockMilkReadingSource` (rastgele 3-60 kg, 0,1 adımlı; `Milk:MockDevice:FixedKg` doluysa deterministik); diğer ortamlarda `UnavailableMilkReadingSource` (503 `device_unavailable`, toplayıcı elle girer). Gerçek cihaz bu arayüzü uygulayıp `MilkModule`'de kaydedilir. Cihaz okumasıyla kayıt `source: Device` + `deviceReadingId` ile gönderilir (kimliğin cihazdan gelip gelmediği sunucuda doğrulanmaz; bkz. kalan riskler).
* **Bildirim**: her yeni kayıtta ve düzeltmede hanenin aktif sorumlusuna uygulama içi bildirim (`milk.recorded` "Bugün sabah 23,5 kg süt kaydedildi." / `milk.corrected` "... süt kaydı düzeltildi: 23,5 → 24,0 kg."); SMS tercihli hanelere de uygulama içi, **SMS gitmez**. Toplu gönderimde aynı haneye birden çok yeni kayıt TEK bildirimde birleşir ("3 süt kaydı eklendi, toplam 33,0 kg"); tekrar gönderilen paket ikinci bildirim üretmez. İçerikte ad/TC/telefon yoktur; miktar hanenin kendi bilgisidir.
* **Sorgular**: günlük toplama listesi (`GET records`; tarih, sağım, güzergah, arama, güzergah-dışı süzgeci; toplamlar tüm süzgece uyan kayıtlar üzerinden; **tutar/fiyat yok**), kayıt ayrıntısı + düzeltme geçmişi (`GET records/{id}`; tutar/fiyat yalnızca `Ledger.View`/`Ledger.View.Own`; gerekçe yalnızca personele), hane raporu (`GET households/{id}/report`; en çok 366 gün; tutar yalnızca cari hesabı görebilene; çiftçi başkasının hanesinde 404).
* **Mutabakat** (`GET reconciliation?periodId=`, `POST reconciliation/export` -> `.xlsx`; izin `Reports.View`: muhasebe + YK): dönem bazında hane başına kayıt sayısı, toplam kg (süt kayıtları), cari kg (defter), fark işareti, devir, süt alacağı, kesintiler, ödemeler, hakediş (kapanış; dönem açıksa güncel hesap). Dışa aktarma mali veri çıkışı olduğundan POST/komut ve audit'li (kim indirdi); hücreler formül enjeksiyonuna karşı metin olarak yazılır.
* **Yeni izin**: `Milk.Routes.Manage` (muhasebe, mali DEĞİL). `Faz3_SutTakip` migration'ı bunu mevcut muhasebe rolüne ekler; **izin önbelleği bellekte olduğundan migration sonrası uygulamayı yeniden başlatın.** Diğer süt izinleri (`Milk.Record.*`) Faz 1'den beri katalogdaydı. **`Milk.Record.CorrectAny` MALİ izindir** (geçmiş kaydı değiştirmek hakedişi değiştirir): yalnızca mali rollerde bulunur, sistem sahibi gibi mali izin yasaklı rollere verilemez; `Milk.Record.Create` mali değildir. **Toplu uç audit kaydı:** tek haneli toplu istekte audit ana satırının "adına yapılan hane" alanı doldurulur; çok haneliyse boş kalır ve özet metne hane sayısı yazılır ("Toplu süt kaydı (N hane): ..."). Toplu istekte `items` içinde `null` öğe 400 döner. Idempotent tekrar başka toplayıcının kaydına denk gelirse yanıtta toplayıcı adı gizlenir.
* **Yeni hata kodları**: `milk_record_exists`, `client_id_conflict`, `price_not_defined`, `device_unavailable`, `milk_record_immutable`, `milk_backdate_limit` (OpenAPI hata şemasında; çakışma yanıtlarında `existingRecord` alanı).
* **Yapılandırma** (`Milk`): `MaxKgPerSession`=2000, `MaxBatchSize`=200, `ClockSkewMinutes`=5, `MaxBackdateDays`=2, `MockDevice:FixedKg` (boş), `MockDevice:MinKg`=3, `MaxKg`=60.
* **Demo (yalnızca Development)**: "Demo Güzergah" (DEMO-001..003 sıralı, Demo Süt Toplayıcı atanmış) ve bu haneler için dönem içindeki son birkaç günün sabah/akşam kayıtları (`DemoMilkSeed`; kayıtlar gerçek süt çekirdeğinden geçer, cari kayıtlarla tutarlıdır).

## Production veritabanı rolleri ve audit koruması

`audit_logs` tablosu PostgreSQL trigger'ıyla değiştirilemez; ancak tablo sahibi trigger'ı kaldırabilir. Bu yüzden Production'da yetkiler ayrılır:

* **Faz 2 tetikleyicileri (defter, fiyat geçmişi, hakediş, dönemler) yalnızca bu ayrımla gerçek koruma sağlar.** Migration kullanıcısı ile çalışma zamanı kullanıcısı AYRI olmalıdır: çalışma zamanı rolü tablo sahibi değildir ve `TRIGGER` yetkisi yoktur (tablo sahibi ya da `TRIGGER` yetkisi olan rol tetikleyiciyi kapatabilir). Bu ayrım Production hazırlığında (Faz 10) yapılır ve doğrulanır; geliştirmede tek kullanıcı kullanılır, bu yüzden orada tetikleyiciler yalnızca kazara hatalara karşı korur.
* **Uygulama rolü** (`ConnectionStrings__Default`): yalnızca DML (`SELECT/INSERT/UPDATE/DELETE`) yetkili; tablo sahibi DEĞİL, şema/DDL yetkisi yok. `audit_logs` üzerinde ayrıca:
  ```sql
  REVOKE UPDATE, DELETE, TRUNCATE ON audit_logs FROM multikoop_app;  -- yalnızca SELECT, INSERT kalır
  ```
* **Migration (sahip) rolü**: ayrı bir rol/bağlantı (tablo sahibi); yalnızca dağıtım adımında kullanılır (`dotnet ef migrations script --idempotent` çıktısı ya da `dotnet ef database update`). Uygulama çalışırken bu role bağlanılmaz.
* **Production'da migration `Down` çalıştırılmaz.** Geri dönüş gerekirse düzeltici (ileri yönlü) migration yazılır; `Down` yalnızca geliştirmede kullanılır.
* Audit'i atlayan veri değiştirme (`ExecuteUpdate`/`ExecuteDelete`/ham SQL) yasaktır; `AuditBypassArchitectureTests` kaynağı tarar (tek istisna `AdvisoryLocks.cs`: `pg_advisory_xact_lock`). `ConnectionStrings__Default` içine `Include Error Detail` EKLENMEZ (kısıt hatası ayrıntısı kişisel veri taşıyabilir).

## Rol, mali rol ve sistem sahibi kuralları (Faz 1A düzeltmeleri)

Belge: `docs/roller-ve-izinler.md` (Alınan Kararlar 5-8). Sunucuda zorlanır, testle korunur:

* **Mali rol** = en az bir mali (`IsFinancial`) izin içeren rol; ad değil içerik belirler, çalışma zamanında hesaplanır (`RoleDto.isFinancial`). Mali rolü yalnızca `Users.FinancialRoles.Manage` (yönetim kurulu) atar/kaldırır; mali olmayan rolü `Users.Manage` (sistem sahibi). Rol paketinde mali izin ekleme/çıkarma `Roles.FinancialPermissions.Manage` (YK), mali olmayan izinler `Roles.Manage` (SS) gerektirir.
* **Sistem sahibi rolüne sahip kullanıcıya mali rol atanamaz, mali rolü olan kullanıcıya sistem sahibi rolü verilemez** (kim yaparsa yapsın; atamada ve rol paketi düzenlemede 409). Sistem sahibi rolüne yalnızca belgedeki SS sütunu izinleri eklenebilir (beyaz liste); `Users.Manage` ve `Roles.Manage` çıkarılamaz.
* Son **aktif** sistem sahibinin rolü kaldırılamaz / hesabı pasifleştirilemez (PostgreSQL advisory kilidiyle serileştirilir).
* Yönetim kurulu, mali rol atamak için kullanıcıları (ad, maskeli TC, roller; **telefon yok**), rolleri ve izin kataloğunu görebilir.
* Pasif kullanıcı yalnızca `ReactivateUser` ile açılır; hane sorumlusu yapma, personel açma ve Excel aktarımı pasif hesapta 409 verir.
* Eşzamanlı isteklerde tekillik ihlali (PostgreSQL `23505`) 500 değil 409 `conflict` olur (genel Türkçe mesaj; kişisel veri yok).
* Audit kayıtlarında rol işlemlerinin ayrıntısı (`details`: rol adı/anahtarı, mali rol işareti, hedef kullanıcı kimliği, eklenen/çıkarılan izin kodları) bulunur. Kişi adı kayda YAZILMAZ (değişmez kayıt düzeltilemez/silinemez; KVKK); `actorName`/`targetUserName` okunurken güncel kişi kaydından çözülür.
* Anahtarlar: şifreleme ve HMAC anahtarı farklı olmalı; `KeyVersion` > 1 ise önceki tüm sürümler `RetiredKeys`'te olmalı; Production'da `appsettings.Development.json` anahtarları kullanılırsa açılış durur.

**Bilinen davranış (bu fazda değişmedi):** Pasif bir hanenin aktif sorumlusu, hane pasif olsa da "kendi hanesi" (👤) izinlerini korur; hane durumu izin hesabına katılmaz.

### Sistem sahibi rol birleşimi (Karar 9), mali personel (Karar 10) ve açılış kurtarma

* SS rolüne sahip bir kullanıcının **tüm rollerinin izin birleşimi** SS beyaz listesinin (belgedeki SS sütunu) içinde kalmalıdır. Atamada (`AssignRole`, `CreateStaffUser`) aşan rol 409 ile reddedilir; SS'li bir kullanıcının taşıdığı role beyaz liste dışı izin eklenmesi de 409'dur (mesaj hangi izinlerin dışarıda olduğunu ve çözüm yolunu söyler). SS'li kullanıcısı olmayan bir rolün paketi serbestçe düzenlenir. `Faz1A_SsBeyazListe` migration'ı mevcut veritabanlarında SS rolünü beyaz listeye göre budar (liste `RoleSeed.SystemOwnerAllowedPermissions` sabitinden üretilir).
* **Mali rolü olan personel iki adımda açılır:** sistem sahibi personeli rolsüz (ya da mali olmayan rollerle) açar, yönetim kurulu mali rolü atar. `CreateStaffUser` mali rol içeren istekte bu yönde 403 mesajı verir. Veteriner mali rol olarak kalır.
* **Açılış durursa (`VerifyInvariants`)**: "hem sistem sahibi hem mali rol" ya da "SS'li kullanıcının rol birleşimi beyaz liste dışı" ise uygulama hata mesajıyla açılmaz (kişisel veri yazmaz, yalnızca sayı). Kurtarma (sahip rolüyle, DB üzerinde):
  1. Hangi kullanıcıların ihlal ettiğini bulun (`user_roles` ile SS rolü ve mali/aşan rol kesişimi).
  2. O kullanıcılardan ihlale yol açan rolü kaldırın: `DELETE FROM user_roles WHERE user_id = '<id>' AND role_id = '<aşan rol id>';` (ya da SS rolünü kaldırın; en az bir aktif SS kalmalı).
  3. Gerekirse rolün fazla izinlerini silin: `DELETE FROM role_permissions WHERE role_id = '<rol id>' AND permission_code IN (...);`
  4. Uygulamayı yeniden başlatın. Bu elle düzeltmeler audit'e yazılmaz; yapan kişi ve gerekçe ayrıca kayıt altına alınmalıdır.

## Giriş akışları (Faz 1B)

Uçlar (`/api/auth/...`, hepsi `[AnonymousAccess]` komutlarıdır; yalnızca `change-pin` oturum ister): `otp/request`, `otp/verify`, `login`, `refresh`, `logout`, `change-pin`. Bildirimler: `GET /api/notifications`, `POST /api/notifications/{id}/read`, `POST /api/notifications/read-all`. Anonim uçlara IP başına dakikalık hız sınırı (`Auth:RateLimit:PerMinute`, IPv6 /64'e göre) ve **eşzamanlılık sınırı** uygulanır (aşağıda); ikisi de 429 `too_many_requests`. Personel için: `POST /api/households/{id}/otp-quota/reset` (izin `Households.OtpQuota.Reset`, yalnızca muhasebe).

* **PIN:** 6 hane rakam. Reddedilenler: tüm haneler aynı; ardışık artan/azalan (döngüsel dahil: 890123, 321098); tekrarlı desen (121212, 123123, 112233); 19xx/20xx ile başlayan; TC'nin ya da telefonun (5XXXXXXXXX, 05XXXXXXXXX, 905XXXXXXXXX) herhangi 6 haneli parçası (`PinPolicy`). PIN, sunucu HMAC anahtarıyla mühürlenip Identity `PasswordHasher` ile saklanır.
* **OTP:** 6 hane, hash'li, 5 dk, tek kullanımlık, yeni kod eskisini iptal eder. **Yanlış kod sayacı TC+IP başınadır** (varsayılan 15 dk'da 5 yanlış -> o TC için o IP'den OTP doğrulama 15 dk kilitlenir; kayıtlı/kayıtsız TC için aynı 429 yanıtı). Başka bir IP'den gelen yanlış denemeler kurbanın geçerli kodunu YAKMAZ; kodun kendi sayacı yalnızca dağıtık kaba kuvvete karşı geniş üst sınırdır (`Auth:Otp:MaxWrongAttemptsPerCode`, varsayılan 50 = %0,005 tahmin olasılığı). İstek yanıtı her durumda aynıdır; istek yolunda yalnızca `otp_request_jobs` satırı eklenir, eşleştirme/kota/SMS arka plan çalışanındadır (`AuthBackgroundWorker`, veritabanı kuyruğu; Hangfire bu faz için kurulmadı: kuyruk istekle aynı transaction'da yazılır, yeniden başlatmada kaybolmaz, ek şema/bağımlılık gerekmez; Hangfire import/rapor fazlarında gelir). Kota yalnızca `sms_log`a yazılan (gerçekten gönderilen) SMS'leri sayar. **İstek sınırları:** IP başına saatte 200 (`Auth:Otp:MaxQueuedPerIpPerHour`; ofis/CGNAT ortak IP'si köylüleri engellemesin) ve asıl sınır TC+telefon çifti başına saatte 10 (`MaxQueuedPerPersonPerHour`); sınır aşılsa da yanıt ve yapılan iş aynıdır. **Kota sıfırlama:** muhasebe hanenin sorumlusunun günlük OTP kotasını sıfırlayabilir (`otp_quota_resets`; `sms_log` silinmez, kota yalnızca sıfırlamadan sonrasını sayar; takılı OTP doğrulama kilidi de kalkar; audit: `ResetOtpQuotaCommand`, kim/hangi hane).
* **Arka plan işleri:** OTP/uyarı SMS kuyruğu `FOR UPDATE SKIP LOCKED` ile alınır (`QueueClaims`; birden çok API örneği aynı işi iki kez almaz), her iş kendi DI kapsamında/transaction'ında işlenir. Hata: iş geri alınır, `attempts` artar, `next_attempt_at` ile bekletilir; `Auth:Worker:MaxAttempts` (5) dolunca `failed_at` işaretlenir ve kuyruk onu bir daha almaz (zehirli iş kuyruğu kilitlemez). Uyarı SMS'i gönderim hatasında bu şekilde yeniden denenir (OTP SMS'i denenmez: kullanıcı yeni kod ister). Periyodik temizlik (saatte bir, `audit_logs`a dokunmaz): işlenmiş/başarısız kuyruk satırları, eski deneme/kilit kayıtları, iptal edilmiş ya da tanıma süresini aşmış cihazlar (`Auth:Retention:TrustedDeviceDays`), okunmuş bildirimler 90 gün / tümü 180 gün.
* **SMS:** `ISmsSender`; yalnızca sahte `ConsoleSmsSender` var. Metin (OTP) yalnızca Development'ta loga yazılır. Development/Testing dışında `Sms:Provider` gerçek sağlayıcı değilse açılış durur (Faz 9'a kadar Production açılmaz).
* **Cihaz tanıma:** başarılı girişte `deviceToken` (rastgele, yalnızca SHA-256 özeti `trusted_devices`'ta) verilir; giriş isteğinde gönderilir (çerez modunda `mk_device`). **Tanınan cihaz tanımı (CLAUDE.md'deki "geçerli refresh token'ı olan cihaz"ın uygulaması):** aynı kullanıcıya bağlı, **iptal edilmemiş** ve **son 90 günde (`Auth:Refresh:DeviceRecognitionDays`) başarılı giriş ya da refresh görmüş** cihaz (`trusted_devices.last_seen_at` her başarılı girişte ve her refresh'te yenilenir; refresh zincirinin mutlak ömrü de 90 gündür, yani sıradan kullanımda ikisi aynıdır). Kilitler yalnızca tanınmayan cihazlara uygulanır. Güvenlik ağı: tanınan cihazdan art arda 10 yanlış PIN'de cihaz iptal olur (tanınmayana düşer). Çıkış, PIN değişimi/sıfırlama, çalınma tespiti, sorumlu değişimi, pasifleştirme cihazı iptal eder.
* **Kilitler:** TC+IP 5 yanlış/15 dk -> o IP 15 dk; TC başına 30 yanlış/60 dk -> TC 60 dk; **son 24 saatte (`Lock:WideLockCountWindowHours`) 3 geniş kilit -> PIN geçersiz (yalnızca OTP), ANCAK hesap sahibi son 30 günde (`Lock:OwnerActiveDays`) tanınan cihazından başarılı giriş/refresh yaptıysa PIN geçersizleşmez** (TC kilidi yine uygulanır; tanınan cihaz zaten kilitten muaftır). IPv6 adresleri /64 önekine indirgenir. **Atomiklik:** önce TC advisory kilidi altında kilit/sınır kontrolü + "bekleyen" deneme satırı eklenir (yer ayırma), sonra PIN doğrulanır; başarıda satır silinir, başarısızlıkta onaylanır ve kilit/uyarı kararları verilir; böylece eşzamanlı isteklerin en çok sınır kadarı doğrulamaya ulaşır. Sayaçlar `login_failures`/`login_locks` olay satırlarıdır, TC başına advisory kilit altında ayrı transaction'da yazılır (eşzamanlı denemede kayıp yok). Kilit ve ret yanıtları kayıtlı/kayıtsız TC için aynıdır. Tanınmayan cihaz hatalarında hesap sahibine saatte en fazla bir uyarı (hane SMS tercihliyse SMS, değilse uygulama içi bildirim).
* **Refresh:** rotasyon; kullanılmış token tekrar gelirse zincir + cihaz iptal, erişim belirteçleri `TokenVersion` ile hemen geçersiz (`TokenTheftDetected` audit). Kayan ömür 30 gün, mutlak 90 gün (`Auth:Refresh`). **Tolerans:** rotasyonla kullanılmış belirteç `Auth:Refresh:ReuseToleranceSeconds` (30 sn) içinde yeniden gelirse (eşzamanlı yenileme, zayıf ağda yeniden deneme, çift sekme) çalınma sayılmaz; aynı zincirde eşdeğer geçerli yeni belirteç verilir (en çok `MaxReplaysInTolerance`=3 kardeş; ilk yanıtın belirteci yalnızca özetle saklandığından aynısı verilemez). Tolerans dışı yeniden kullanım çalınmadır. Çalınma bildirimi kullanıcı başına saatte en fazla bir. Çıkış sonrası erişim belirteci doğal süresi (15 dk) dolana kadar geçerlidir (PIN değişimi/sıfırlama/pasifleştirme/sorumlu değişimi/çalınma ise `TokenVersion` ile hemen keser).
* **Web (çerez modu):** istek `X-Auth-Mode: cookie` başlığı taşırsa refresh/cihaz belirteçleri gövdede dönmez; `HttpOnly; Secure; SameSite=Strict; Path=/api/auth` çerezleriyle taşınır. CSRF: SameSite=Strict + özel başlık zorunluluğu (çapraz kaynaktan ancak CORS ön-uçuşuyla gönderilebilir; Production'da CORS kapalı) + Origin eşleşmesi + `Sec-Fetch-Site: cross-site` reddi. Development'ta Vite (5173) için `Auth:AllowedOrigins`'e kaynak eklenir ya da Vite proxy kullanılır.
* **Gerçek IP:** `Proxy:KnownProxies` / `Proxy:KnownNetworks` (CIDR) ile yapılandırılan güvenilir vekillerden `X-Forwarded-For` kabul edilir (Docker/Caddy: örn. `Proxy__KnownNetworks__0=172.16.0.0/12`). Yapılandırma yoksa başlıklar tamamen yok sayılır. **Production'da bu ayar ZORUNLUDUR:** yoksa tüm istemciler Caddy'nin tek IP'si görünür (TC+IP kilidi ve hız sınırı herkesi birlikte etkiler); açılışta Warning düzeyinde açık uyarı loglanır. IP `IClientIp` ile tek yerde okunur ve HMAC özeti saklanır.
* **Audit:** `LoginCommand`, `RequestOtpCommand`, `SetPinWithOtpCommand`, `RefreshTokenCommand`, `LogoutCommand`, `ChangePinCommand`, `LoginLockApplied`, `PinInvalidated`, `TokenTheftDetected`, `DeviceDemoted` (hepsi `TechnicalOperations`). Kilit yanıtları audit'e yazılmaz (şişme). TC/OTP/PIN/belirteç hiçbir yere yazılmaz.

### Eşzamanlılık sınırı ve bağlantı havuzu

Her giriş isteği audit transaction'ı için bir, kilit/sayaç yazımı için kısa süreli ikinci bir bağlantı tutar (en çok 2). `/api/auth/*` için küresel `ConcurrencyLimiter`: `Auth:RateLimit:MaxConcurrent` (varsayılan **32**) eşzamanlı istek, `QueueLimit` (varsayılan 100) bekleyen; fazlası 429 `too_many_requests`. **MaxConcurrent, Npgsql havuz boyutunun (varsayılan `Maximum Pool Size=100`) yarısından az olmalıdır;** havuzu küçültürseniz bunu da düşürün. Kilit yazımları ayrı kapsamda kalır (audit transaction'ı geri alınsa da sayaç kalmalı).

### Production dağıtım ön koşulları ve yayın öncesi duman testi

İki ayar **zorunludur** (Caddy arkasında):

* `Proxy__KnownNetworks__0=<Caddy ağı CIDR>` (örn. `172.16.0.0/12`): gerçek istemci IP'si ve istek şeması (https) için. Eksikse açılışta Warning loglanır (IP kilitleri herkesi birlikte etkiler).
* `Auth__AllowedOrigins__0=https://<alan-adı>`: web çerez modu Origin doğrulaması için (Caddy arkasında şema `http` göründüğünde tarayıcının `https` Origin'i aksi hâlde reddedilir). **Eksikse Production/Staging açılışı hata vererek durur.**

Yayın öncesi duman testi: (1) açılış logunda proxy uyarısı yok; (2) panelden `otp/request` -> `otp/verify` ve `login` (çerez modu) 200 döner, `mk_refresh` çerezi `HttpOnly; Secure; SameSite=Strict; Path=/api/auth`; (3) `refresh` ve `logout` gövdesiz çalışır; (4) yanlış PIN ile 5 deneme sonrası 429 ve loglarda/`login_locks`te gerçek (proxy'nin değil) istemci IP'sinin ayrı hash'i; (5) başka bir kaynaktan (`Origin: https://baska.example`) çerez modu POST'u 403 alır; (6) `GET /api/audit-logs` yalnızca yetkili kullanıcıda 200.

### Bilinen kalan riskler (kabul edildi)

* Muhasebenin OTP kota sıfırlaması, TC+telefon başına saatlik 10 istek sınırını (`otp_request_jobs`) sıfırlamaz: TC+telefonu bilen biri mağdurun OTP isteklerini bir saat düşürebilir.
* Dağıtık OTP yakma: kodun toplam yanlış deneme üst sınırı 50'dir; çok sayıda IP'si olan saldırgan (≥10 IP) bir kodu yakabilir (maliyeti yüksek; yeni kod istenir).
* Eşzamanlılık sınırlayıcı tek bölümlüdür (`/api/auth/*` hepsi aynı havuzu paylaşır): yoğun bir saldırı meşru girişleri de 429'a düşürebilir.
* Rol seed'i/migration ile eklenen izin (`Households.OtpQuota.Reset`) veritabanına yazılır, ancak izin önbelleği bellekte tutulduğundan migration sonrası **uygulamanın yeniden başlatılması gerekir**.
* Uyarı SMS'i: günde 1 sınırı yalnızca "tanınmayan cihaz" uyarısı içindir; kritik uyarılar (PIN geçersiz, oturum çalınma şüphesi) bu kotadan muaftır (çalınma saatte 1 ile seyreltilir).

### Yeni yapılandırma anahtarları (Faz 1B reviewer düzeltmeleri)

`Auth:RateLimit:MaxConcurrent`=32, `QueueLimit`=100 · `Auth:Lock:WideLockCountWindowHours`=24, `OwnerActiveDays`=30, `OtpIpMaxFailures`=5, `OtpIpWindowMinutes`=15, `OtpIpLockMinutes`=15 · `Auth:Otp:MaxWrongAttemptsPerCode`=50 (eski `MaxWrongAttempts` kalktı), `MaxQueuedPerIpPerHour`=200, `MaxQueuedPerPersonPerHour`=10, `MaxAlertSmsPerPersonPerDay`=1 (SMS tercihli kişiye günde en çok 1 uyarı SMS'i; fazlası uygulama içi bildirim) · `Auth:Refresh:ReuseToleranceSeconds`=30, `MaxReplaysInTolerance`=3 · `Auth:Worker:MaxAttempts`=5, `RetryBackoffSeconds`=30 · `Auth:Retention:TrustedDeviceDays`=30, `LockDays`=7, `ReadNotificationDays`=90, `AnyNotificationDays`=180.

### Geliştirmede demo sistem sahibiyle giriş

`appsettings.Development.json` `Bootstrap:SystemOwner` TC `10000000146`, telefon `5550000000` ile ilk sistem sahibini açar (PIN yoktur; repoda PIN bulunmaz).

```bash
dotnet run --project src/MultiKoop.Api --launch-profile http
curl -X POST http://localhost:5080/api/auth/otp/request -H "Content-Type: application/json" \
  -d '{"nationalId":"10000000146","phone":"5550000000"}'
# ~1 sn içinde API konsolunda: "SAHTE SMS [Otp] -> +90555***00: Multi-Koop doğrulama kodunuz: 123456 ..."
curl -X POST http://localhost:5080/api/auth/otp/verify -H "Content-Type: application/json" \
  -d '{"nationalId":"10000000146","code":"<konsoldaki kod>","newPin":"<kendi belirlediğiniz kolay olmayan 6 haneli PIN>"}'
# yanıttaki accessToken ile: Authorization: Bearer <accessToken>; sonraki girişler /api/auth/login (nationalId + pin + deviceToken)
```
