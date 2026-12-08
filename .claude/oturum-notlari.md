# Oturum Notları

Bu dosya, her sohbetin sonunda Claude tarafından güncellenir. Amaç, bir sonraki sohbette kaldığımız yerden devam edebilmektir.
En yeni oturum en üstte yer alır.

**Format:** Tarih → Yapılanlar → Alınan kararlar → Açık konular / Sıradaki adımlar

---

## ▶ Bir sonraki sohbette İLK İŞ

1. **Faz 1B reviewer düzeltmeleri tamamlandı** (2026-12-08, commit `1934bf7`, dal GitHub'a gönderildi). Kullanıcı tüm sorularda önerileri kabul etti; CLAUDE.md güncellendi. Reviewer kısa turu: temiz (önemli bulgu düzeltildi).
2. **Faz 1C (web ekranları) tamamlandı** (2026-12-08): giriş akışları, haneler, Excel içe aktarma, kullanıcılar/roller, audit (sunucu süzgeçleri + işlem türleri ucu), bildirimler; reviewer turu + düzeltmeler yapıldı. Production'da `Auth__AllowedOrigins__0` zorunlu (yoksa açılmaz), `Proxy__KnownNetworks` gerekli (uyarı). Refresh'te oturum yalnızca 401/403'te biter.
3. **Faz 1 PR'ı (#2) açık** — birleştirme kararı kullanıcıda. Kullanıcı ekranları elle denedi, "güzel çalışıyor".
4. **Faz 2 (cari hesap, fiyatlar, hakediş) tamamlandı** (2026-12-08), dal `faz-2-cari-hesap` (Faz 1 dalının üzerinde; #2 birleşince main'e taşınacak). Backend + web, iki reviewer turu + kısa tur temiz. Kararlar CLAUDE.md'de. Ekranlar tarayıcıda henüz elle denenmedi (fiyat grafiği gerçek çizimi testte yok). Sıradaki: Faz 3 (süt takip).

5. **Faz 3 (süt takip) — YARIM** (dal `faz-3-sut-takip`, Faz 2 dalı üzerinde; PR #3 açık). Backend ajanı bitirdi (birim 356, entegrasyon 222 — ajan raporu), WIP olarak commit edildi. **Kullanım sınırı nedeniyle yarım kaldı:**
   - Testler ana oturumda geçti: birim 356/356, entegrasyon 222/222, web 147/147. Reviewer turu tamamlandı, kritik yok. **Kullanıcıya sorulacak:** (1) toplayıcı geçmiş tarihli süt kaydını kaç gün geriye girebilsin (şu an açık dönem içinde sınırsız; öneri: en çok 2 gün, daha eskisini muhasebe); (2) `Milk.Record.CorrectAny` (ve belki `Create`) mali izin sayılsın mı (öneri: CorrectAny mali). **Düzeltilecek küçükler:** toplu uçta audit 'adına yapılan hane' boş; MKP08 tetikleyicisinde corrected_kg değişince revision artmalı; toplu istekte null öğe 500 riski (validator); idempotent tekrarda başka toplayıcının adı gizlensin.
   - Kullanıcı kararları (CLAUDE.md'ye yazıldı) **henüz koda uygulanmadı**: (1) hiç fiyatı olmayan kalemde ilk fiyat bugünden girilebilsin; (2) toplayıcının aynı gün düzeltme penceresi ölçüm gününe göre olsun (şu an sunucuya yazıldığı güne göre); (3) pasif haneye süt kaydı engelli kalsın (mevcut).
   - Kullanıcı isteği: backend bitince web ekranlarını sonraki oturuma bırak. Faz 3 PR'ı web de bitince açılacak.

**Çalışma düzeni:** Ajan geliştirir → build/testleri ana oturumda tekrar çalıştırırım → reviewer → bulgular (kullanıcı kararı gerekirse sorarım) → düzeltme → reviewer kısa turu → PR. Her faz ayrı dalda. Uzun işlerde ajan 10 dk sessiz kalınca durdurulabiliyor: ajanlara "uzun tek komut çalıştırma, testleri proje proje" de; takılırsa SendMessage ile kaldığı yerden devam ettir.

**Ortam:** Docker Desktop açık olmalı (`multikoop-db`, `127.0.0.1:5434`; açmak için `cd docker && docker compose up -d`). Entegrasyon testleri: `MULTIKOOP_TEST_DB="Host=localhost;Port=5434;Database=multikoop_test;Username=multikoop;Password=multikoop_dev"`. dotnet çıktısı Türkçe; İngilizce için `DOTNET_CLI_UI_LANGUAGE=en`. Demo sistem sahibi (yalnızca yerel, sahte): TC `10000000146`, telefon `5550000000`; OTP API konsolunda "SAHTE SMS" satırında. PIN repoya/notlara yazılmaz.

---

## 2026-12-04/05 — Oturum 1 (devam): Faz 0 birleşti, Faz 1A + 1B

### Yapılanlar

**Faz 0** — PR #1 kullanıcı tarafından birleştirildi.

**Faz 1** — dal `faz-1-kimlik-hane-yetki` (GitHub'a gönderildi, **PR henüz yok**). Son commit `62fd338`.
- `docs/roller-ve-izinler.md` kullanıcıyla hazırlandı (10 rol, tüm fazları kapsayan izin matrisi, kararlar 1–10).
- **1A** (commit'ler `5545e1c`, `c831b92`, `0c3b35b`): hane (üye no) / kişi (TC AES-GCM + HMAC, telefon E.164) / kullanıcı; sorumlu geçmişi ve değişimi; izin kataloğu (belgeyle testle bağlı), çalışma zamanında düzenlenebilir roller, izin önbelleği; yetki decorator'ı (izin bildirmeyen istek reddedilir) + JWT; audit (tek transaction, KVKK, DB trigger ile değiştirilemez, ayrıntılar); Excel üye içe aktarma (önizleme → uygula, dosya güvenliği); 23505→409; bootstrap + demo seed. Reviewer **3 tur**: 1. tur 9 önemli bulgu → düzeltildi; 2. tur 1 kritik (SS mali olmayan rol üzerinden beyaz listeyi aşıyordu) → düzeltildi; 3. tur temiz.
- **1B** (commit `62fd338`): `/api/auth/` otp/request, otp/verify, login, refresh, logout, change-pin; PIN kuralları; PIN HMAC mühür + PasswordHasher; kilitler (TC+IP 5/15dk, TC 30/saat, 3 dolumda PIN geçersiz) yalnızca tanınmayan cihaza; cihaz belirteci (90 gün, tanınan cihazdan 10 yanlışta düşer); uyarı bildirimi (kanal tercihine göre, saatte 1); numaralandırma koruması (aynı yanıt/süre, OTP isteği DB outbox + BackgroundService); SMS kotası yalnızca gönderilen SMS; ForwardedHeaders yalnızca yapılandırılmış proxy'den; web için httpOnly çerez modu + CSRF önlemleri; uygulama içi bildirim tablosu ve uçları. Production gerçek SMS sağlayıcısı olmadan açılmaz (Faz 9).
- Testler (kendim çalıştırdım): backend birim **239/239**, entegrasyon **105/105**; web 10/10, typecheck/lint temiz; OpenAPI/Orval güncel.
- 1B'nin **reviewer turu yapıldı, bulgular henüz düzeltilmedi** (aşağıda).

### Alınan kararlar (bu oturumda)
- Rol izin paketlerini **sistem sahibi** düzenler; **SS mali veri göremez** (sert yasak: SS'ye mali rol hiçbir yolla atanamaz; SS'nin tüm rollerinin birleşimi beyaz liste içinde; SS rolünden kullanıcı/rol yönetimi izinleri çıkarılamaz).
- **Mali rol** = en az bir mali izin içeren rol; mali rolleri ve paketlerdeki mali izinleri **yalnızca YK** yönetir. Bugün mali roller: Kasiyer, Muhasebe, Yönetim kurulu, Veteriner. Mali personel iki adımda açılır (SS rolsüz açar, YK atar).
- **YK veteriner kayıtlarını göremez**; veteriner mali rol olarak kalır.
- **Hakediş:** muhasebe hazırlar, YK onaylar, dönem kilitlenir.
- **Hane ekleme/düzenleme, sorumlu değişimi, Excel üye aktarma yalnızca muhasebe.**
- **Pasif kullanıcı** yalnızca açık "yeniden aktifleştir" ile açılır.
- **Telefonlar `+90` (E.164)** biçiminde saklanır (CLAUDE.md'de).
- **Kimlik altyapısı:** kendi kullanıcı modeli + Identity `PasswordHasher` (CLAUDE.md güncellendi).
- Excel: Mahalle/Mevki alanı eklenmez; "Önceki Dönem Devir Borcu" Faz 2'de muhasebe izniyle ayrı aktarılır. `kooperatif-ornek.xlsx` yapay zekâ üretimi, referans değil.
- Push iznini her faz için ayrıca sormuyorum (onaylanan "dal + PR" akışının parçası); birleştirme her zaman kullanıcıda.

### Faz 1B reviewer bulguları (düzeltilmedi — kullanıcıyla birlikte bakılacak)

Kritik yok. Build/test temiz (5 koşunun 5'i 105/105; bir koşuda 1 test Npgsql hatasıyla düştü, tekrarlamadı — muhtemel neden Ö6).

- **Ö1 — Kilit yarışı (düzeltilmeli):** "kilidi kontrol et → PIN doğrula → hatayı kaydet" atomik değil. 60 eşzamanlı istekte doğru PIN, 5 hata kilidinin içinde 200 aldı. Öneri: doğrulamadan önce TC advisory kilidi altında yer ayır (hata satırını önce ekle, başarıda sil) ya da başarıdan sonra kilidi yeniden oku.
- **Ö2 — Bağlantı havuzu tükenmesi / DoS (düzeltilmeli):** her giriş isteği audit transaction'ı + LoginGuard için ikinci bağlantı tutuyor; 300 eşzamanlı istekte 201×500. Öneri: `/api/auth/*` için eşzamanlılık sınırlayıcı (havuzun yarısından az) veya kilit yazımlarını transaction dışına almak.
- **Ö3 — PIN geçersizleştirme saldırısı (kullanıcı kararı):** yalnızca TC bilen biri tanınmayan cihazlardan ~3 saatte 3×30 yanlış deneme yapıp PIN'i geçersiz kılabiliyor; sahip tanınan cihazından da PIN'siz kalıyor (CLAUDE.md'nin amacına aykırı). Ayrıca sayım "son başarılı girişten beri" olduğundan refresh ile oturum sürdüren kullanıcıda 30 güne kadar birikiyor.
- **Ö4 — OTP akışını engelleme (kullanıcı kararı):** `otp/verify`'da TC/IP kilidi yok; TC bilen biri yanlış kodlarla her gelen OTP'yi ~1 sn'de yakabilir (ilk giriş ve PIN'imi unuttum fiilen kilitlenir). TC+telefon bilen biri günlük OTP kotasını (5) sessizce tüketebilir.
- **Ö5 — Refresh yarışı (kullanıcı kararı):** aynı refresh token ile eşzamanlı yenileme (zayıf ağda mobil yeniden deneme, çift sekme) "çalınma" sayılıyor → kullanıcı sessizce çıkarılıyor, her kayıp istek için ayrı "oturum çalınma" bildirimi (seyreltme yok).
- **Ö6 — Arka plan işi (düzeltilmeli):** `SKIP LOCKED` yok (birden fazla örnekte çift işleme/çift SMS); bir işte SaveChanges hatası "zehirli iş" yaratıp kuyruğu kilitliyor; uyarı SMS'i gönderim hatasında yeniden denenmiyor. Öneri: iş başına yeni scope, `ChangeTracker.Clear()`, hata sayacı, `FOR UPDATE SKIP LOCKED`.
- **Ö7 — OTP isteğinde IP başına saatte 20 sınırı (kullanıcı kararı):** kooperatif ofisi Wi-Fi'si / operatör ortak IP'si (CGNAT) arkasındaki köylüler 20. istekten sonra SMS alamıyor, yanıt aynı olduğu için fark etmiyor; ilk dağıtım gününde sorun olur.
- **Küçükler:** K1 IPv6 /64 normalizasyonu yok (adres rotasyonuyla IP kilidi aşılır); K2 production'da `Proxy__KnownNetworks` ayarlanmazsa herkes tek IP görünür (açılışta uyarı/README'de zorunlu); K3 `trusted_devices`, `notifications` temizliği yok, saldırgan rastgele TC'lerle kalıcı audit satırı üretebilir; K4 cihaz tanıma tanımı CLAUDE.md'deki "geçerli refresh token'ı olan cihaz"dan farklı (iptal edilmemiş + son 90 günde görülmüş) — belgede netleştir; K5 Safari'de dev'de Secure çerez; K6 çıkış sonrası access token 15 dk geçerli (README'de belgeli, kabul edilebilir); K7 SMS tercihli hanelere kişi başı günde 3 uyarı SMS'i tetiklenebilir (maliyet).
- Doğrulanan iyi noktalar: numaralandırma (yanıt/süre farkı ~0.5 ms), çerez/CSRF, production korumaları, oturum iptalleri, gizli değerlerin hiçbir yerde olmaması, eşzamanlı OTP doğrulaması.

### Kullanıcıya sorulacaklar (önerilerimle)
1. **Ö3 PIN geçersizleştirme:** (a) mevcut davranış; (b) PIN geçersizliği yalnızca son N günde tanınan cihazdan başarılı giriş/refresh yoksa uygulansın + sayım zaman penceresiyle sınırlansın; (c) PIN geçersizliği yerine TC kilidini uzatma + personel yardımıyla sıfırlama. **Önerim: (b)** — CLAUDE.md'deki "hesap sahibi kendi cihazından kilitlenmez" amacını korur.
2. **Ö4 OTP engelleme:** (a) mevcut; (b) OTP isteyen IP'ye bağla (CGNAT'ta zayıf); (c) yanlış OTP denemesi ayrıca TC+IP kilidiyle sayılsın (başka IP'den gelen yanlışlar kurbanın kodunu yakmasın). **Önerim: (c)** + kota dolunca personelin (muhasebe) OTP kotasını sıfırlayabilmesi.
3. **Ö5 refresh yarışı:** (a) 10–30 sn tolerans penceresi (aynı token tekrar gelirse çalınma sayma, aynı sonucu döndür); (b) mevcut sert davranış. Her durumda çalınma bildirimi saatte bire seyreltilsin. **Önerim: (a), 30 sn.**
4. **Ö7 OTP IP sınırı:** sınırı yükselt / ilk dağıtımda yapılandırmayla gevşet / IP yerine TC+telefon bazlı yap. **Önerim:** IP sınırını yüksek tut (örn. 200/saat) + asıl sınırı TC+telefon bazlı yap.
5. **Hangfire:** 1B ajanı OTP/SMS kuyruğu için Hangfire yerine DB outbox + BackgroundService kullandı (gerekçe: aynı transaction, restart'ta kaybolmaz, ek bağımlılık yok). CLAUDE.md'de Hangfire var; Hangfire Excel/PDF/rapor fazlarında gelecek. **Önerim:** kabul et, CLAUDE.md'ye not düş.
6. **PIN kuralı:** "19/20 ile başlayan her PIN reddedilir" (CLAUDE.md'deki doğum yılı kuralı) — PIN uzayının %2'si; sorun değil ama kullanıcıya bilgi.
7. **Çıkış sonrası** access token'ın 15 dk geçerli kalması kabul mü? (Önerim: kabul; PIN değişimi/pasifleştirme/çalınma anında keser.)

### Faz 1C (web) için 1B ajanının notları
- Orval yeniden üretildi (commit'te güncel).
- Akış: `otp/request` → `otp/verify` (PIN belirleme) ve `login`; ikisinde de `X-Auth-Mode: cookie` gönder; refresh/logout gövdesiz. Access token bellekte; 401'de bir kez refresh dene.
- Hata kodları: 401 `unauthorized` (mesajda "PIN'imi unuttum" yönlendirmesi), 429 `too_many_attempts`, 400 `invalid_otp`, PIN kuralı ihlalinde 400 `validation_failed` + `errors.newPin[0]`.
- Dev: Vite proxy ya da `Auth:AllowedOrigins`'e `http://localhost:5173`.
- Docker/Caddy: `Proxy__KnownNetworks__0=<caddy ağı CIDR>` verilmeli.

### Açık konular / ileriki fazlar
- **Faz 10 (2026-12-08):** DB kullanıcılarını ayır (migration/tablo sahibi ≠ uygulama kullanıcısı, uygulamada TRIGGER yetkisi yok) — yoksa defter/audit/dönem kilidi tetikleyicileri kapatılabilir. Production'da `Auth__AllowedOrigins__0` + `Proxy__KnownNetworks` + gerçek SMS sağlayıcısı + duman testi. `docs/yol-haritasi.md` Faz 10'a eklendi.
- Su: örnek dosyadaki "maks 15 saat" büyük ihtimalle tek seferlik üst sınırın değeri — Faz 8'de netleştir.
- Faz 6: market ürün açıklamasının ertesi ay silinmesi (depolama şişmesi için düşünülmüştü; önerim: silmeyelim, itirazlarda gerekli; gerekirse arşiv).
- Eski projedeki diğer kurallar (havuz kapasitesi/dolum süresi, bölge kısıtları, "çiftçi başvurur, çalışan yerleştirir", telefon değişikliğinde 72 saat bekleme) **ilerledikçe** değerlendirilecek.
- Pasif hanenin sorumlusu kendi hanesini görmeye devam ediyor (bilinçli değil; ileride karar).
- Web paketi tek parça (~757 kB) — sayfalar arttıkça böl.
- Rol seed'i var olan rollere yeni izin eklemez → sonraki fazlarda yeni izinleri rollere bilinçli ekleyen migration gerekir.

---

## 2026-12-04 — Oturum 1: Tasarım değerlendirmesi ve yeniden başlangıç

### Yapılanlar
- CLAUDE.md okundu, tasarım değerlendirmesi yapıldı; kullanıcı soruları `Soru-Cevap.md`'de cevapladı (git-ignore'lu).
- CLAUDE.md'ye "Tasarım Kararları" bölümü eklendi.
- Eski proje (github.com/skose241/KoopApp) mimari eksiklikler nedeniyle durduruldu; bu depoda yeniden başlandı. Ajan tanımları uyarlanarak `.claude/agents/` altına eklendi.
- Yol haritası (`docs/yol-haritasi.md`, Faz 0–10) onaylandı: mobil Faz 5; Hizmet Talep = makine, Tarım Ticaret = gübre/ilaç + depo.
- Faz 0 (iskelet): backend .NET 10 modüler monolit + kendi CQRS, web Vite/React/AntD/Orval, Docker PostgreSQL, CI. PR #1.

### Alınan kararlar
- Merkezi cari hesap (append-only, fiyat snapshot'ı, dönem kapanışı, eksi bakiye devri; veteriner ayrı). Hane = cari hesabın sahibi (üye no), tek sorumlu. Tek kooperatif. Uygulamayı kullanmayan hanelere SMS. Süt yalnızca kg. Küpe no ile hayvan. Su + makine ortak rezervasyon motoru; su için yalnızca tek seferlik üst sınır. 4 ajan yeterli. Yetki doğrulamadan önce; web + API aynı alan adında. Tanınan cihaz esaslı kilit.
