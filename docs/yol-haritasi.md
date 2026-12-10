# Yol Haritası

Bu belge, projenin hangi sırayla geliştirileceğini tanımlar. Sıra, modüllerin birbirine bağımlılığına göre belirlenmiştir: her faz, kendinden öncekilerin üzerine kurulur.

## Çalışma Düzeni

* Her faz **ayrı bir dalda** geliştirilir ve **PR ile** `main`'e alınır. PR açmayı ve testler/CI geçince birleştirmeyi Claude yürütür *(2026-12-10, kullanıcı kararı)*.
* Akış: ajan geliştirir → build/testler ana oturumda tekrar çalıştırılır → reviewer-agent inceler → bulgular düzeltilir → PR.
* Büyük fazlar gerekirse birden fazla PR'a bölünür.
* Bir fazın "bitti" sayılması için: testler geçer, OpenAPI ve Orval çıktısı günceldir, reviewer'da kritik/önemli bulgu kalmaz.
* Dış bağımlılıklar (SMS sağlayıcı, süt ölçüm cihazı, TÜRKVET) geliştirme boyunca sahte (mock) uygulamayla çalışır; gerçekleri yayın hazırlığında bağlanır.

## Fazlar

### Faz 0 — İskelet

* Depo yapısı: `backend/`, `web/`, `mobile/`, `docs/`, `docker/`
* Backend: .NET 10 çözümü, modüler monolit klasör yapısı, kendi CQRS altyapısı (Scrutor + FluentValidation decorator'ları), Serilog, OpenAPI tanımı
* Web: Vite + React + TypeScript + Ant Design (Türkçe), Orval kurulumu
* Docker Compose ile PostgreSQL
* CI (GitHub Actions): build, test, OpenAPI/Orval çıktısı güncel mi kontrolü
* `.gitattributes` ile satır sonu düzeni

### Faz 1 — Kimlik, Hane ve Yetki

* **Hane** (üye numarası), **Kişi**, **Kullanıcı**; hane sorumlusu geçmişi ve sorumlu değişimi
* Rol/izin modeli ve `docs/roller-ve-izinler.md` belgesi (kod bu belgeye göre yazılır)
* İzinlerin sunucu önbelleğinden okunması, değişince önbelleğin temizlenmesi
* İşlem kaydı (audit): işlemi yapan, adına yapılan hane, zaman, eski/yeni değer
* Excel'den üye içe aktarma (önizleme → onay)
* Giriş: TC + 6 haneli PIN, ilk giriş ve "PIN'imi unuttum" için OTP, JWT + refresh token
* Tanınan cihaz, kilit kuralları, tanınmayan cihaz uyarısı; SMS arayüzü (mock)
* Hane başına bildirim kanalı tercihi (Uygulama/SMS)
* Web: giriş akışları, haneler/üyeler, kullanıcılar ve roller

### Faz 2 — Cari Hesap ve Fiyatlar

* Merkezi cari hesap defteri: append-only kayıtlar, ters kayıtla düzeltme, birim fiyat snapshot'ı
* Fiyat tanımları ve geçmişi (`ValidFrom`), herkesin görebildiği fiyat grafiği
* Dönem (ay) yapısı, hakediş hesabı (saf sınıf + birim testler), dönem kapanışı ve kilidi, eksi bakiye devri
* Açılış bakiyelerinin içe aktarılması
* Web: cari hesap dökümü, fiyat yönetimi, hakediş önizleme ve dönem kapanışı

### Faz 3 — Süt Takip

* Sabah/akşam süt toplama kaydı (kg), okunan ve düzeltilen değer, düzelten kişi ve gerekçe
* Süt ölçüm cihazı arayüzü (`IMilkReadingSource`) + mock uygulama
* Offline eşitlemeye hazır API: istemci UUID'si ile idempotent kayıt
* Süt alacağının cari hesaba yansıması; hakedişin uçtan uca çalışması
* Günlük süt kaydı uygulama içi bildirimi (altyapı)
* Web: günlük toplama listesi, düzeltme, hane bazında süt raporu
* **Mutabakat raporu:** demo sürecinde mevcut sistemle karşılaştırma için aylık hakediş özeti

### Faz 4 — Veteriner

* Hayvan kaydı (küpe numarası), haneye bağlı
* Veteriner işlemi: tarih/saat, hane, hayvan, yapılan işlem, kullanılan ilaçlar; bakım ücreti + ilaç bedeli
* Veteriner dökümü cari hesaptan **ayrı**; ödendi/ödenmedi durumu ve filtresi (elden ödeme)
* TÜRKVET için arayüz (şimdilik bağlı değil)
* Web: veteriner ekranları, gelir takibi

### Faz 5 — Mobil Temel

* Expo uygulama iskeleti, giriş akışları (TC + PIN, OTP), tanınan cihaz
* Hane görünümü: günlük/aylık süt, cari hesap ve hakediş dökümü, hayvanların veteriner geçmişi, fiyat grafiği
* Çalışan görünümü: **offline-first süt toplama** (`expo-sqlite` + eşitleme)
* Push bildirim altyapısı (`expo-notifications`)
* Bu fazdan sonra her yeni modül **web + mobil** birlikte geliştirilir

### Faz 6 — Alışveriş Merkezi ve Avans

* Kasiyer işlemleri: veresiye satışların hane hesabına yazılması
* Avans: talep → onay → kasiyer ödemesi; kasa hareketleri ve günlük kasa sayımı
* Mobil: avans talebi ve durumu, alışveriş borçlarının görüntülenmesi

### Faz 7 — Yem, Gübre/İlaç ve Depo

* Yem siparişi: kooperatifin açtığı sipariş dönemleri, çuval adedi, dağıtım
* Gübre/ilaç satışı (çuval/paket adedi)
* Depo: fiziksel ve rezerve stok, sipariş, 3 günde teslim alınmayan siparişin otomatik iptali (Hangfire), kritik stok uyarısı
* Anlaşmalı firma fiyatlarının ve işlem bedellerinin girilmesi
* Mobil: sipariş verme, stok durumu, sipariş takibi

### Faz 8 — Rezervasyon Motoru (Su + Makine)

* Ortak kaynak rezervasyon motoru: kaynak, zaman aralığı, durum, DB seviyesinde çakışma engeli
* **Su:** kuyular/havuzlar, tek seferlik üst sınır, iki rezervasyon arası minimum süre, havuz su durumu
* **Makine:** makineler, saatlik rezervasyon, operatör müsaitliği
* Onay/red, onaylanan rezervasyonun SMS bildirimi (zaman-saat)
* Kullanım saatlerinin cari hesaba yansıması
* Mobil: talep gönderme ve durum takibi

### Faz 9 — Bildirimler ve Raporlar

* Gerçek SMS sağlayıcısının bağlanması (BTK onaylı başlık), SMS kotası
* Tüm onay/red bildirimlerinin uygulama içi ve SMS kanallarında tamamlanması
* PDF dökümler (QuestPDF): aylık hakediş dökümü, veteriner dökümü
* Yönetim kurulu raporları; "kendi talebini onayladı" kayıtlarının filtresi

### Faz 10 — Yayın Hazırlığı

* Hostinger VPS kurulumu, Docker Compose, Caddy (HTTPS), günlük `pg_dump` yedeği ve sunucu dışı kopya
* Güvenlik: anahtar yönetimi (TC şifreleme, JWT), CORS, güvenlik başlıkları, proxy arkasında gerçek IP testi
* Veritabanı kullanıcılarının ayrılması: migration (tablo sahibi) kullanıcısı yalnızca dağıtımda kullanılır; uygulama tablo sahibi olmayan, TRIGGER yetkisi olmayan ayrı kullanıcıyla bağlanır. Aksi hâlde append-only defter, audit ve dönem kilidi tetikleyicileri uygulama kullanıcısınca kapatılabilir.
* Production ayarları: `Auth__AllowedOrigins__0` (zorunlu), `Proxy__KnownNetworks` (Caddy ağı), gerçek SMS sağlayıcısı; yayın öncesi duman testi (`backend/README.md`)
* KVKK: aydınlatma metni, açık rıza, log saklama süresi; bildirimler için saklama kuralı (ör. okunmuş ve 6 aydan eski bildirimlerin silinmesi)
* Gerçek üye verisinin içe aktarılması ve tek seferlik şifrelerin dağıtımı
* Sonrası: 1 aylık sahte veriyle kullanılabilirlik testi → 2 aylık demo (mevcut sistemlerle paralel)

## CLAUDE.md'deki Kavramların Fazlara Dağılımı

| Kavram | Faz |
| --- | --- |
| Süt Takip Uygulaması | 3 (+ mobil 5) |
| Veteriner Uygulaması | 4 |
| Alışveriş Uygulaması | 6 |
| Yem Sipariş Modülü | 7 |
| Tarım Ticaret Modülü (gübre/ilaç, depo) | 7 |
| Sulama Rezervasyon Modülü | 8 |
| Hizmet Talep Modülü (makine) | 8 |
