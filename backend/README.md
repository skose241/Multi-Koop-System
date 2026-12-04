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

## Production veritabanı rolleri ve audit koruması

`audit_logs` tablosu PostgreSQL trigger'ıyla değiştirilemez; ancak tablo sahibi trigger'ı kaldırabilir. Bu yüzden Production'da yetkiler ayrılır:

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

Uçlar (`/api/auth/...`, hepsi `[AnonymousAccess]` komutlarıdır; yalnızca `change-pin` oturum ister): `otp/request`, `otp/verify`, `login`, `refresh`, `logout`, `change-pin`. Bildirimler: `GET /api/notifications`, `POST /api/notifications/{id}/read`, `POST /api/notifications/read-all`. Anonim uçlara IP başına dakikalık hız sınırı uygulanır (`Auth:RateLimit:PerMinute`, 429 `too_many_requests`).

* **PIN:** 6 hane rakam. Reddedilenler: tüm haneler aynı; ardışık artan/azalan (döngüsel dahil: 890123, 321098); tekrarlı desen (121212, 123123, 112233); 19xx/20xx ile başlayan; TC'nin ya da telefonun (5XXXXXXXXX, 05XXXXXXXXX, 905XXXXXXXXX) herhangi 6 haneli parçası (`PinPolicy`). PIN, sunucu HMAC anahtarıyla mühürlenip Identity `PasswordHasher` ile saklanır.
* **OTP:** 6 hane, hash'li, 5 dk, tek kullanımlık, 5 yanlış denemede yanar, yeni kod eskisini iptal eder. İstek yanıtı her durumda aynıdır; istek yolunda yalnızca `otp_request_jobs` satırı eklenir, eşleştirme/kota/SMS arka plan çalışanındadır (`AuthBackgroundWorker`, veritabanı kuyruğu; Hangfire bu faz için kurulmadı: kuyruk istekle aynı transaction'da yazılır, yeniden başlatmada kaybolmaz, ek şema/bağımlılık gerekmez; Hangfire import/rapor fazlarında gelir). Kota yalnızca `sms_log`a yazılan (gerçekten gönderilen) SMS'leri sayar.
* **SMS:** `ISmsSender`; yalnızca sahte `ConsoleSmsSender` var. Metin (OTP) yalnızca Development'ta loga yazılır. Development/Testing dışında `Sms:Provider` gerçek sağlayıcı değilse açılış durur (Faz 9'a kadar Production açılmaz).
* **Cihaz tanıma:** başarılı girişte `deviceToken` (rastgele, yalnızca SHA-256 özeti `trusted_devices`'ta) verilir; giriş isteğinde gönderilir (çerez modunda `mk_device`). Tanınan = aynı kullanıcıya bağlı, iptal edilmemiş, son 90 gün içinde faaliyet görmüş cihaz. Kilitler yalnızca tanınmayan cihazlara uygulanır. Güvenlik ağı: tanınan cihazdan art arda 10 yanlış PIN'de cihaz iptal olur (tanınmayana düşer). Çıkış, PIN değişimi/sıfırlama, çalınma tespiti, sorumlu değişimi, pasifleştirme cihazı iptal eder.
* **Kilitler:** TC+IP 5 yanlış/15 dk -> o IP 15 dk; TC başına 30 yanlış/60 dk -> TC 60 dk; başarılı giriş olmadan 3 geniş kilit -> PIN geçersiz (yalnızca OTP). Sayaçlar `login_failures`/`login_locks` olay satırlarıdır, TC başına advisory kilit altında ayrı transaction'da yazılır (eşzamanlı denemede kayıp yok). Kilit ve ret yanıtları kayıtlı/kayıtsız TC için aynıdır. Tanınmayan cihaz hatalarında hesap sahibine saatte en fazla bir uyarı (hane SMS tercihliyse SMS, değilse uygulama içi bildirim).
* **Refresh:** rotasyon; kullanılmış token tekrar gelirse zincir + cihaz iptal, erişim belirteçleri `TokenVersion` ile hemen geçersiz (`TokenTheftDetected` audit). Kayan ömür 30 gün, mutlak 90 gün (`Auth:Refresh`). Çıkış sonrası erişim belirteci doğal süresi (15 dk) dolana kadar geçerlidir (PIN değişimi/sıfırlama/pasifleştirme/sorumlu değişimi/çalınma ise `TokenVersion` ile hemen keser).
* **Web (çerez modu):** istek `X-Auth-Mode: cookie` başlığı taşırsa refresh/cihaz belirteçleri gövdede dönmez; `HttpOnly; Secure; SameSite=Strict; Path=/api/auth` çerezleriyle taşınır. CSRF: SameSite=Strict + özel başlık zorunluluğu (çapraz kaynaktan ancak CORS ön-uçuşuyla gönderilebilir; Production'da CORS kapalı) + Origin eşleşmesi + `Sec-Fetch-Site: cross-site` reddi. Development'ta Vite (5173) için `Auth:AllowedOrigins`'e kaynak eklenir ya da Vite proxy kullanılır.
* **Gerçek IP:** `Proxy:KnownProxies` / `Proxy:KnownNetworks` (CIDR) ile yapılandırılan güvenilir vekillerden `X-Forwarded-For` kabul edilir (Docker/Caddy: örn. `Proxy__KnownNetworks__0=172.16.0.0/12`). Yapılandırma yoksa başlıklar tamamen yok sayılır. IP `IClientIp` ile tek yerde okunur ve HMAC özeti saklanır.
* **Audit:** `LoginCommand`, `RequestOtpCommand`, `SetPinWithOtpCommand`, `RefreshTokenCommand`, `LogoutCommand`, `ChangePinCommand`, `LoginLockApplied`, `PinInvalidated`, `TokenTheftDetected`, `DeviceDemoted` (hepsi `TechnicalOperations`). Kilit yanıtları audit'e yazılmaz (şişme). TC/OTP/PIN/belirteç hiçbir yere yazılmaz.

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
