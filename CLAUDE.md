# Köy Kooperatifi Projesi

> **Oturum notları kuralı (Claude için):**
>
> * Her sohbetin başında `.claude/oturum-notlari.md` dosyasını oku ve kaldığımız yeri oradan hatırla.
> * Kullanıcı sohbeti kapatacağını söylediğinde ("kapatıyorum", "bitirelim", "özet al" vb.), o oturumun özetini bu dosyanın **en üstüne** (önceki oturumların üstüne) ekle.
> * Özet Türkçe ve sade olmalı; başlıklar: Yapılanlar, Alınan kararlar, Açık konular / Sıradaki adımlar. PIN/şifre gibi gizli değerler notlara yazılmaz.
>
> **Ajanlar:** `.claude/agents/` altında backend-agent, web-agent, mobile-agent ve reviewer-agent (kod yazmaz) tanımlıdır. Ajan işini bitirince build/testler ana oturumda tekrar çalıştırılır, ardından reviewer-agent incelemesi yapılır.

## Kavramlar

* Veteriner Uygulaması
* Alışveriş Uygulaması
* Süt Takip Uygulaması
* Yem Sipariş Modülü
* Sulama Rezervasyon Modülü
* Hizmet Talep Modülü
* Tarım Ticaret Modülü

> **(!) Uygulama** yazanlar, şu anda farklı kaynaklardan da olsa elde var olan ve kullanılan özellikler.  
> **(!) Modül** yazanlar ise mevcutta dijital yollarla olmayıp defter/çağrı usulü kullanılan özellikler.

---

## Projenin Amacı

* Bu proje; mevcut bir köydeki tarım kooperatifinin işleyişine kolaylık sağlamak, çiftçiler için dijital takip, yöneticiler ve çalışanlar için ise dijital işlem yapılabilmesi için amaçlanmıştır. Proje ilk etapta bir prototip olarak hazırlanacaktır ve bu süreçte rol ayrımı ve izinler konusunda kararsız kalınan konular olabilir. İlk hedef; projenin kullanılabilirliğini test etmektir. Proje bitiminden sonraki 1 aylık süreçte, belli periyotlarda sahte girdilerle işlem yapıp sistemin kullanılabilirliği ve kalitesi test edilecektir. Daha sonraki hedef ise; projeyi, kooperatif yönetimine sunup 2 aylık bir demo sürecini yürütebilmek olacaktır. Bu demo sürecinde mevcut uygulamalar kullanılmaya devam edilecek ve gerçek veriler eş zamanlı olarak hem mevcutta kullanılan uygulamalara hem de bu projeye girilecektir.

* Kooperatif sahibi aynı zamanda bir veteriner olduğu için bu projede **"veteriner uygulaması"** eklentisi kurulacaktır. Bu uygulamada veteriner, yaptığı her işlemi kaydeder. Hangi çiftçiye hangi gün ve saatte gelip ne hizmet verdiğini, kullandığı ilaçları vs sisteme girerek kazancını takip edebilir. Mevcuttaki uygulamaya çiftçinin erişimi yoktur. Hayvanlarına yaptırdığı işlemlerin tarihini kendisi not alarak veya veterinere sorarak süreç yürütmeye çalışır. Bu proje ile bu sıkıntıyı çözmek de amaçlanmaktadır. Çiftçi hangi günlerde hangi hayvanına hangi işlemin yapıldığını görebilmeli ve tedavi süreçlerinde vs ona göre plan yapabilmelidir. Ayrıca fatura bilgisi tutmak, ödenen ve ödenmeyen faturaların filtresini yapmak da amaçlanmaktadır.

* Kooperatife bağlı bir alışveriş merkezi vardır ve burada barkod üzerinden ürün okutup uygulamaya kayıt imkanı bulunmaktadır. Aynı zamanda bu uygulama, çiftçi hesaplarını da barındırır ve hesaba yazdırılan borçların miktarı görüntülenebilir. Bu borçlar, çiftçinin nakit sorunu olduğunda **"avans"** istemesi ve alışverişte veresiye usulü yazdırdığı para olabilir. Avans konusu onaya bağlıdır. Kasiyer sadece onay sonrası kasadan nakit verir.

* Kooperatif, bünyesine bağlı olan her çiftçiden sabah-akşam kendi minibüsleri ile süt toplar. Toplanan bu sütler için elektronik ölçüm cihazı kullanılmakta kayıtlar muhasebe programına aktarılmaktadır. Bu proje ile elektronik cihazın değişimi ve okunan değerin yeni projeye geçirilmesi amaçlanmaktadır. Toplanan sütler, anlaşmalı olunan firmaya tırlar vasıtası ile gönderilir. Tır, süt firmasına ait olsa da şoförler kooperatifin elemanlarıdır.

* Her bir çiftçi aylık alacak olduğu yem sayısını kooperatifin belirlediği aralıklarda sütü toplayanlara defter üzerinden yazdırır. Anlaşmalı olunan firma, tır yollar ve kooperatif çalışanları çiftçilere, alınan sayıya göre dağıtım yapar.

* Alışveriş merkezine gelen malzeme tırları ve indirmesi ilgili firmaya aittir. Muhasebe, anlaşmalı olunan firmalardaki fiyat ve yapılan işlem bedellerini sisteme girer. Zamana bağlı fiyat grafiği ise herkes tarafından görüntülenebilir.

* Çiftçiler tarlasını sulayacak olduklarında ilgili çalışandan çağrı usulü rezervasyon alır. Köyün belli yerlerinde dağılmış olan kuyular, çalışanın onayı sonrasında belli kişilere açılır. Saate göre rezervasyon yaptırılır ve bir üst sınır vardır. Ayrıca 2 randevu arası gene belli bir süre kısıdı vardır. Bu projeye eklenecek olunan bu modül sayesinde çiftçiler online şekilde talep gönderebilirler ama onay beklemeleri gerekir.

* Kooperatife bağlı makinaların çiftçiye hizmeti vardır. Bu modülü ekleyerek gene dijital talep yapılabilir ama bu da onaya bağlıdır. Rezervasyon, saat usulüdür.

* Gübre/ilaç satışı da vardır.

* Depoda fazladan yem/gübre vs tutulur, sıkıntıda olan çiftçi depoya gelerek kendisi alır. Siparişi verdikten sonra 3 günlük sürede teslim almazsa iptal olur ve stok güncellenir. Bu modül sayesinde depodaki stok durumunu göstererek çiftçi ve yönetim kuruluna uyarı verilmesi amaçlanmaktadır.

---

## Kooperatifin İşleyişi

* Çiftçi aylık satmış olduğu sütten gelen kazancından kooperatife bağlı modüllerden aldığı işlem bedelinin kesilmesi sonucu kalan parayı kazanır. Veteriner faturası bu kapsama girmez ve süt kazancından kesilmez. Veterinere elden teslim vardır. Eksi bakiye diğer aya aktarılır.
* Her bir hanede tek bir çiftçi hesabı vardır. Bu sayede aynı telefon numarası 1'den fazla hanede bulunmaz.

---

## Kooperatif Çalışanlarının Rol Tanımı

* Alışveriş merkezinde siparişleri geçen ve kasa girdi/çıktısı yapan kasiyer
* Su için talep alıp atama yapan ve kuyuların bağlı olduğu havuzdaki su durumunu kontrol eden sucu
* Her gün süt toplamasını yapan ve okunan değeri deftere kayıt olan kişi *(Amaç kontrolü sağlamaktır. Yanlış okunan değer düzeltilir)*
* Makinaları, hizmette kullanan kişi
* Depoda siparişlerin alımını kontrol eden kişi
* Bedel ve tutar bilgilerini güncelleyen ve çiftçiye parasını veren kişi
* Yönetim kurulu
* Veteriner *(hem yönetim kurulu hem de veteriner girişi olsun uygulamasında)*

> Roller izin tabanlı olacaktır. Atanan izinler sonradan değiştirilebilmelidir.

---

## Sistem Sahibinin Rolü

* Sistem sahibi, sistemi yöneten ayrı bir aktör olarak tasarlanacaktır.

---

## Proje Sonunda Hedeflenen İşleyiş

* Web ve mobil tarafına ayrı ayrı yapılacak bu proje için çiftçiye sadece mobil, çalışan ve yönetim kuruluna ise web+mobil düşünülmektedir.
* Çiftçi hesapları mevcuttaki alışveriş uygulamasından çekilip her birine tek seferlik şifre verilecek ve sonrasında kendi şifreleri ile giriş yapılacaktır.
* Mobilde kooperatifin tüm modülleri üzerinden istek gönderilebilecektir. Çalışanlar, çiftçiler adına istek gönderebilirler. Bu istekler kayıt altına alınıp kim tarafından yapıldığı gösterilecektir.

---

## Sistem Bildirim Türü

Projede 2 farklı bildirim türü olacaktır:

* **SMS Bildirimi:** Sisteme ilk girişte ve şifremi unuttum seçeneğinde tek seferlik kod/onaylanan rezervasyonun bilgilendirmesi (zaman-saat)
* **Uygulama İçi Bildirim:** Günlük sisteme girilen süt kaydı/tüm onay-red bildirimleri

---

## Yapılacak Olan İşlem Bedellerinin Fatura Kesim Türü

* **Yem/gübre:** `çuval adedi`
* **İlaç:** `paket adedi`
* **Su/Makine:** `saat üzeri`
* **Toplanan süt:** `kg`

### Veteriner Modülü

* Bakım parası + ilaç bedeli

---

## Teknoloji Paketi

### Backend

* ASP.NET Core Web API — .NET 10 (LTS)
* EF Core (ORM)
* Kendi CQRS handler yapısı (vertical slice, komut/sorgu ayrımı, Scrutor ile otomatik kayıt)
* FluentValidation (giriş doğrulama)
* Scrutor (dependency injection decorator/assembly scanning)
* Kendi kullanıcı modeli + ASP.NET Core Identity'nin `PasswordHasher`'ı (PIN saklama) *(2026-12-04, kullanıcı kararı — Identity'nin kullanıcı/şifre modeli TC + PIN + OTP akışına ve TC'nin şifreli + HMAC saklanmasına uymadığı için tam Identity kullanılmaz)*
* JWT + refresh token
* Hangfire + Hangfire.PostgreSql (arka plan işleri — Excel/PDF import, raporlar, ağır hesaplamalar). *OTP/SMS kuyruğu Hangfire yerine DB outbox + BackgroundService ile çalışır (aynı transaction, yeniden başlatmada kaybolmaz) — 2026-12-08, kullanıcı kararı*
* Serilog (loglama)
* ClosedXML (Excel okuma/yazma)
* PdfPig (PDF okuma)
* QuestPDF (PDF rapor üretme)
* OpenAPI tanımı (`Microsoft.AspNetCore.OpenApi`)
* xUnit (test; Testcontainers ileriye bırakıldı, kritik hesaplamalar DB'den bağımsız saf sınıflarda test edilir)

### Veritabanı

* PostgreSQL

### Web Frontend (Kooperatif Paneli)

* React + TypeScript
* Vite (build tool)
* Ant Design (UI kütüphanesi)
* TanStack Query (veri/cache yönetimi)
* Ant Design Charts (fiyat grafikleri ve raporlar)
* `react-i18next` (çoklu dil altyapısı, ileride gerekirse)

### Mobil (Çiftçi + Çalışan Uygulaması)

* React Native + Expo
* React Native Paper (UI — Material Design/Android uyumlu)
* React Navigation
* TanStack Query (web ile aynı kütüphane, tutarlı cache/retry mantığı)
* React Hook Form + Zod (form + validasyon, Zod şemaları Orval ile backend OpenAPI tanımından üretilir)
* `expo-sqlite` (offline/yerel depolama)
* `expo-notifications` (push bildirim)
* `react-native-gifted-charts` (fiyat grafiği)

### Web + Mobil Ortak

* Orval (OpenAPI'den TypeScript tipi, Zod şeması ve TanStack Query hook üretimi)

### Altyapı / Hosting

* Docker + Docker Compose (API + PostgreSQL, tek sunucuda; gerekirse Redis)
* Caddy (reverse proxy + HTTPS)
* Günlük yedekleme: `pg_dump` + sunucu dışına kopyalama
* Hostinger KVM VPS, Türkiye lokasyonu (geliştirme ve ilk yayın); kalite netleşirse Natro/Turhost gibi yerli kurumsal sağlayıcıya geçiş değerlendirilecek

### Bildirim

* **SMS:** Bir aggregator (Netgsm, İletiMerkezi vb.) üzerinden, BTK onaylı başlık (sender ID)
* **Uygulama içi bildirim:** Günlük süt miktarı, fiyat değişimi gibi sık tekrarlanan bilgilendirmeler için (`expo-notifications` ile)

### Kimlik Doğrulama

* Üyelik kayıtları Excel'den import edilip TC no + telefon no eşleşmesiyle ilk giriş; tek seferlik OTP (SMS) sonrası kullanıcı kendi şifresini belirler; sonraki girişlerde şifre + "şifremi unuttum" durumunda tekrar OTP
* Giriş sonrası oturum JWT + refresh token ile sürdürülür
* Giriş tanımlayıcısı TC kimlik no'dur (personel dahil herkes); telefon yalnızca OTP'nin gideceği yerdir
* **Şifre = 6 haneli, yalnızca rakam (PIN);** kolay PIN'ler (aynı haneler, ardışık/tekrarlı desenler, doğum yılı biçimi, kişinin TC'si veya telefonunun parçası) reddedilir
* **Kilit kuralları:**
  * TC+IP birlikte (aynı TC'ye aynı IP'den 5 yanlış denemede 15 dk IP kilidi)
  * TC başına geniş sınır (1 saatte 30 yanlış denemede 1 saat TC kilidi; bu sınır kısa bir zaman penceresinde art arda 3 kez dolarsa PIN geçersiz olur, yalnızca OTP ile yeni PIN belirlenir; hesap sahibi son 30 günde kendi tanınan cihazından giriş/oturum yenileme yaptıysa PIN geçersizleşmez)
* SMS (OTP) kotası yalnızca gerçekten gönderilen SMS'leri sayar; kota dolunca yanıt değişmez, SMS sessizce gönderilmez. Muhasebe bir kişinin günlük OTP kotasını sıfırlayabilir
* Yanlış OTP denemeleri TC+IP bazında sayılır; başka yerden gelen yanlış denemeler kişinin geçerli kodunu geçersiz kılamaz
* OTP isteğinde IP başına sınır yüksek tutulur (ortak Wi-Fi/CGNAT); asıl sınır kişi (TC+telefon) bazındadır
* Aynı refresh token kısa tolerans (30 sn) içinde tekrar gelirse çalınma sayılmaz; çalınma bildirimleri saatte bire seyreltilir
* Tolerans dışında tekrar gelen eski refresh token, yerine verilen yeni token **hiç kullanılmadıysa** (zayıf ağda yanıt kaybolmuştur) kabul edilir ve kullanılmayan iptal edilir; yeni token kullanıldıysa ya da iptal edilen sonradan gelirse çalınma sayılır *(2026-12-10, kullanıcı kararı)*
* Bu "yanıt kayboldu" kabulünün **üst sınırı 7 gündür** (eski token'ın ilk kullanımından itibaren); daha geç gelen eski token çalınma sayılmadan sessizce reddedilir (uyarı gitmez, cihaz tanınır kalır), kişi PIN ile yeniden girer *(2026-12-12, kullanıcı kararı)*

---

## Tasarım Kararları

> Ön tasarım değerlendirmesi sonucunda alınan kararlar (2026-12-04).

### Kapsam ve Mimari

* Proje **tek kooperatife** özgüdür; çoklu kiracı (tenant) yapısı yoktur. "Multi" ifadesi, kooperatiflerde bulunan modüllerin birçoğunu aynı anda barındırmayı ifade eder.
* Tüm modüller eksiksiz tamamlanacaktır. Geliştirme sırası bağımlılığa göredir: önce kimlik doğrulama + hane/kişi + roller + cari hesap, ardından diğer modüller.
* Modüler monolit: modüller tek API projesinde ayrı klasör/namespace olarak tutulur.
* Para ve miktar alanlarında her yerde `decimal` / `numeric` kullanılır; `float` kullanılmaz.
* **İstek işleme sırası (CQRS decorator zinciri):** Loglama → Yetki → Doğrulama → Audit → Handler. Yetki doğrulamadan önce çalışır; yetkisiz istek alan hatalarını görmez ve audit kaydına girmez.
* **Web paneli ve API aynı alan adında** sunulur (Caddy: panel `/`, API `/api`). Production'da CORS açılmaz.

### Cari Hesap (Ledger)

* Tüm modüllerin ürettiği borç/alacaklar merkezi bir **cari hesap defterine** yazılır.
* Kayıtlar yalnızca eklenir (append-only); düzeltme ters kayıt ile yapılır.
* Her kayıtta: hane, tutar, kaynak modül + kaynak kayıt, birim (çuval/paket/saat/kg), miktar, **işlem anındaki birim fiyat (snapshot)**, işlemi yapan kişi, adına yapılan hane bulunur.
* Aylık hakediş = süt alacağı − modül kesintileri. Dönem kapanınca kilitlenir; eksi bakiye devir kaydı olarak sonraki aya aktarılır.
* Veteriner kayıtları bu deftere girmez; ayrı tutulur ve süt kazancından kesilmez.
* Hakediş hesabı DB'den bağımsız saf sınıfta yazılır ve test edilir.
* Sistemdeki kayıtlar yasal fatura değil **işlem dökümüdür**; yasal faturalama mevcut muhasebe programında kalır.
* **Hakediş dönemi** süt firmasının ödeme dönemine göredir (ör. ayın 15'inden ertesi ayın 14'üne); dönem başlangıç günü sabit kodlanmaz, kooperatif tarafından ayarlanır. *(2026-12-08, kullanıcı kararı)*
* Stopaj, Bağ-Kur, borsa payı gibi **yasal kesintiler bu sistemde hesaplanmaz**; mevcut muhasebe programında kalır. Hakediş = süt alacağı − modül kesintileri.
* Dönem kapanışında **ödenmemiş veya kısmen ödenmiş artı bakiye de** (eksi bakiye gibi) devir kaydıyla sonraki döneme aktarılır; kısmi ödeme mümkündür.
* **Süt kg fiyatı herkese tek fiyattır**, `ValidFrom` ile versiyonlanır; haneye özel fiyat yoktur.
* Yeni fiyat **en erken ertesi gün** geçerli olur; henüz yürürlüğe girmemiş fiyat iptal edilebilir (silinmez, iptal olarak işaretlenir). Fiyatları giriş yapmış herkes görür.
* Dönem ancak son günü (Türkiye saati) bittikten sonra kapatılır. Hakediş taslağından sonra deftere kayıt girildiyse YK onayı reddedilir, taslak yeniden hazırlanır.
* Açılış bakiyesi aktarımında pozitif tutar = hanenin borcu, negatif = alacağı.
* Ters (düzeltme) kaydın gerekçesi yalnızca personele görünür; çiftçi kendi dökümünde "Düzeltme kaydı" ve düzeltilen kaydı görür.

### Hane, Kişi ve Kullanıcı

* **Hane:** Kooperatifle iş yapan aile birimi. Cari hesap, süt kayıtları, hayvanlar, siparişler ve rezervasyonlar haneye bağlıdır.
* **Telefon numaraları `+90` biçiminde (E.164: `+905xxxxxxxxx`) saklanır;** her girişte otomatik normalize edilir, tekillik bu değer üzerinden kontrol edilir.
* Her hanenin sisteme giren **tek bir sorumlusu** vardır (TC + telefon).
* Sorumlu değişimi kullanıcı listesinden TC + telefon güncellemesiyle yapılır. Hanenin geçmişi ve bakiyesi korunur; sorumluluk geçmişi tarih aralıklarıyla saklanır, geçmiş kayıtlarda işlemi yapan kişi kaybolmaz. Değişimde eski PIN geçersiz olur, yeni sorumlu ilk girişi OTP ile yapar.

### Roller ve İzinler

* Çalışanlar aynı zamanda çiftçi olabilir. Her kullanıcı **kendi hanesinin** kayıtlarını görür ve kendi adına işlem yapar; çalışan rolüne atanan izinler bunun üzerine eklenir.
* İzinler JWT'ye gömülmez, **sunucu önbelleğinden** okunur; izin değiştiğinde ilgili kullanıcının önbelleği temizlenir.
* Çalışanlar çiftçiler adına işlem yapabilir. Her komutta işlemi yapan kullanıcı ve adına yapılan hane ayrı ayrı kaydedilir (CQRS pipeline'ında audit decorator ile).
* Çalışan **kendi talebini onaylayabilir**; bu kayıtlar "kendi talebini onayladı" olarak işaretlenir ve yönetim kurulu bunları filtreleyebilir.

### Uygulamayı Kullanmayan Çiftçiler

* Bazı çiftçiler sisteme girmeyip çalışanları (ör. muhasebe) arayarak işlem talep eder; işlemi çalışan onlar adına yapar.
* Her hanede bir **bildirim kanalı** tercihi bulunur: *Uygulama* veya *SMS*. SMS tercihli hanelere onay/red sonuçları SMS ile gönderilir. SMS kotası bu mesajları da kapsar.

### Süt Takip

* Süt yalnızca **kg** üzerinden fiyatlanır; kalite analizi yapılmaz.
* Ölçüm cihazının API üzerinden veri paylaştığı varsayılır. Cihaz bir arayüz arkasında soyutlanır (`IMilkReadingSource` vb.); prototipte sahte (mock) uygulama kullanılır.
* Elle giriş ve düzeltme her zaman mümkündür. Okunan değer, düzeltilen değer, düzelten kişi ve gerekçe ayrı ayrı saklanır.
* Toplayıcı uygulaması offline-first çalışır (`expo-sqlite`); her kayıt istemcide üretilen UUID ile idempotent gönderilir.
* *(2026-12-08, kullanıcı kararları)* Her hane için sağım başına (sabah/akşam) **tek ölçüm** kaydı vardır; aynı sağıma ikinci kayıt girilemez, değişiklik düzeltme ile yapılır.
* **Güzergah:** Haneler güzergahlara atanır (atamayı muhasebe yapar). Toplayıcı kendi güzergahının hanelerini sıralı liste olarak görür; aramayla güzergah dışı haneye de kayıt girebilir (yedek toplayıcı), bu kayıt "güzergah dışı" olarak işaretlenir.
* **Düzeltme:** Kaydı yalnızca onu giren toplayıcı ve aynı gün içinde düzeltebilir; başka toplayıcı düzeltemez. Sonraki düzeltmeleri muhasebe dönem kapanana kadar yapar. Gerekçe zorunlu, eski değer saklanır.
* **Bildirim:** Her süt kaydında ve düzeltmede çiftçiye uygulama içi bildirim gider (SMS tercihli hanelere süt bildirimi SMS olarak gitmez).
* Toplayıcı kendi kaydını **toplama günü içinde veya kaydı sisteme girdiği gün içinde** düzeltebilir (toplama günü en çok 2 gün geride); daha sonrasını muhasebe düzeltir. Muhasebenin girdiği kayıtlar güzergah dışı sayılmaz. Pasif haneye süt kaydı girilemez. Toplayıcı tutar/fiyat görmez. Süt kaydından doğan cari kayıt yalnızca süt düzeltmesiyle düzeltilir.
* Bir fiyat kaleminin **hiç fiyatı yoksa ilk fiyat bugünden** geçerli girilebilir; sonraki fiyatlar en erken yarın.
* Toplayıcı geçmiş tarihli süt kaydını **en çok 2 gün geriye** girebilir; daha eskisini muhasebe girer. "Her süt kaydını düzeltme" izni **mali izindir** (yalnızca YK yönetir).
* *(2026-12-11, kullanıcı kararları)* **İnternetsiz toplama:** Toplayıcının telefonuna tüm aktif hanelerin yalnızca **adı ve üye numarası** iner (güzergah dışı arama internetsiz çalışsın diye); TC ve telefon inmez.
* **Çakışma:** Aynı sağıma başka kayıt daha önce girilmişse **sunucudaki kayıt geçerli kalır**; toplayıcı iki değeri de görür, fark varsa muhasebeye başvurur.

### Veteriner

* Hayvanlar **küpe numarası** ile tanımlanır.
* TÜRKVET entegrasyonu yayın öncesine bırakılmıştır; test sürecinde yokmuş gibi çalışılır, ileride bağlanabilmesi için arayüz bırakılır.
* *(2026-12-09, kullanıcı kararları)* Birden çok veteriner desteklenir; **her veteriner yalnızca kendi işlemlerini ve gelirini görür**, hayvan kayıtları ortaktır. Hayvanları veteriner kaydeder, çiftçi kendi hanesinin hayvanlarını ve işlemlerini görür.
* **Üye dışı müşteri:** Veteriner, kooperatif üyesi olmayan müşteriyi (ad + telefon) kaydedebilir; bu müşterilerin sisteme girişi yoktur, yalnızca kaydı oluşturan veteriner görür.
* **Ödeme:** Her işlemin ödenen tutarı tutulur (ödenmedi / kısmen / ödendi); tek ödeme birden çok işleme dağıtılabilir. Ödeme elden yapılır, cari hesaba girmez.
* **Hatırlatma:** İşlemde isteğe bağlı sonraki kontrol/doz tarihi; çiftçiye bir gün önce uygulama içi hatırlatma gider, veterinerin yaklaşan kontroller listesi olur.
* Veteriner kendi hizmet ve ilaç fiyat listesini tutar; işlem girerken fiyat değiştirilebilir, işlemde o anki fiyat saklanır.
* Veteriner işlemlerindeki serbest metinler (açıklama, iç not, ödeme notu, hayvan notu) genel işlem kayıtlarına (audit) yazılmaz; yalnızca veteriner modülünde durur (KVKK). Fazla ödeme alınmaz; ödemesi olan işlem önce ödeme iptal edilmeden iptal edilemez.
* Üye dışı müşterinin hayvanında sahip/durum/not değişikliği yalnızca o müşteriyi kaydeden veterinere açıktır; hayvan notları her veterinerin kendine özeldir. Üye hanelerin hayvanları veterinerler arasında ortaktır.
* Hayvan başka haneye geçerse yeni sahip önceki tedavi geçmişini (tarih, işlem, ilaçlar) görür; önceki sahibin tutar/ödeme bilgisi ve veteriner notları görünmez.
* Kontrol hatırlatması yalnızca uygulama içi bildirimdir; SMS tercihli hanelere SMS gönderilmez.

### Rezervasyon (Su + Makine)

* Su ve makine rezervasyonu **ortak bir kaynak rezervasyon motorunu** kullanır: kaynak, zaman aralığı, durum (beklemede/onaylı/red/iptal), kurallar (üst sınır, iki randevu arası minimum süre).
* Çakışmalar PostgreSQL `tstzrange` + exclusion constraint ile veritabanı seviyesinde engellenir.
* Kaynağa özel kurallar: su için havuz durumu, makine için operatör müsaitliği.
* **Su için sınırlar:** Tek seferlik **üst sınır** vardır (bir rezervasyonda en fazla kaç saat, aralıksız kullanım). **Aylık toplam sınır yoktur**; kullanım sıklığını iki rezervasyon arasındaki minimum süre sınırlar. Bu değerler sabit kodlanmaz, kooperatif tarafından ayarlanır.
* *(2026-12-17, kullanıcı kararları)* **Talep:** Çiftçi kuyuyu/makineyi ve boş bir saati kendisi seçer; çalışan onaylar, reddeder ya da saati değiştirerek onaylar.
* **Bekleyen talep saati tutar** (ilk isteyen); red/iptalde saat açılır, başlama saatine kadar onaylanmayan talep kendiliğinden düşer.
* **Ücret gerçekleşen saate göredir:** iş bitince çalışan gerçek kullanım saatini girer, borç o anda cari hesaba yazılır. Su saat ücreti tüm kuyularda tektir; her makinenin kendi saat ücreti vardır.
* **Su sınırlarının başlangıç değerleri:** tek seferde en fazla **4 saat**; aynı hanenin **aynı kuyudaki** iki rezervasyonu arasında en az **10 gün** (başka kuyudan alabilir). Eski belgedeki "15 saat" aylık sınırdı, kullanılmaz.
* **Makine:** üst sınır ve ara süresi makine başına isteğe bağlıdır, başlangıçta boştur (sınır yok). Operatör **onay sırasında atanır**; aynı operatör aynı saatte iki işe atanamaz.
* **Havuz durumu** sucu tarafından elle girilir: Yeterli / Az / Yok. "Az"da uyarı görünür; "Yok"ta o havuzun kuyularına yeni talep ve onay kapanır.
* **İptal:** Çiftçi onaylı rezervasyonunu başlangıca ayarlanabilir bir süre kalana dek (başlangıç değeri 12 saat) iptal edebilir; sonrasında yalnızca çalışan iptal eder.
* **Gizlilik:** Çiftçi dolu saatleri yalnızca "Dolu" görür; hane adını yalnızca çalışanlar görür.
* *(2026-12-17, Claude'un önerileri, kullanıcı onayladı)* Rezervasyon ve gerçek kullanım **yarım saatlik adımlarla**; rezervasyon en az 1 saat. 24 saat açıktır, en çok **30 gün** ilerisi için talep açılır (ayarlanabilir).
* 10 günlük ara önceki kullanımın bitişinden sayılır; iptal, red, süresi düşen ve "kullanılmadı" kayıtları sayılmaz.
* Çalışan üst sınırı ve ara süresini **gerekçe yazarak aşabilir** (kayıt işaretlenir); çiftçi aşamaz. Çakışma hiçbir zaman aşılamaz.
* Havuz "Yok" olunca önceden onaylanmış rezervasyonlar kendiliğinden iptal olmaz; sucuya listelenir.
* Çiftçi gelmezse çalışan "kullanılmadı" işaretler, borç yazılmaz. Saat ücreti **kullanım günündeki** fiyattır. Yanlış saat girişi ters kayıtla düzeltilir.
* *(2026-12-17, kullanıcı kararları)* **Geç girilen kullanım:** Kullanım gününün dönemi kapandıysa borç, açık döneme "geç girilen kullanım" açıklamasıyla yazılır; gerçek kullanım tarihi ve o günün fiyatı korunur. Hakediş hazırlanırken saati girilmemiş onaylı işler uyarı olarak listelenir (onayı engellemez).
* **Makinede açık talep sınırı:** Bir hanenin aynı makinede en çok **2** açık (bekleyen ya da onaylı, gelecekteki) işi olabilir; sayıyı yönetim kurulu değiştirir, çalışan gerekçe yazarak aşabilir.
* **Ücretsiz onay yok:** Rezervasyon gününde geçerli saat ücreti olmayan kuyu/makine için talep açılabilir ama onaylanamaz; önce muhasebe ücreti girer.

### Diğer Modüller

* Fiyatlar `ValidFrom` ile versiyonlanır; fiyat grafiği bu geçmişten üretilir.
* Depo: fiziksel stok ile rezerve stok ayrı tutulur; 3 günde teslim alınmayan sipariş Hangfire periyodik işiyle iptal edilir ve stok güncellenir; kritik stok eşiği uyarı üretir.
* Yem siparişi: kooperatifin belirlediği aralıklar, açılış/kapanış tarihli **sipariş dönemi** olarak modellenir.
* Avans: talep → onay → kasiyer ödemesi ayrı durumlardır; kasa hareketleri günlük kasa sayımıyla tutarlı olmalıdır.
* *(2026-12-12, kullanıcı kararları)* **Veresiye** fiş toplamı olarak girilir (hane + tutar + fiş no/açıklama); ürün/barkod detayı mevcut alışveriş uygulamasında kalır. **Fiş no zorunludur** (gün+ay+sıra biçiminde, ör. `1712-01`; biçim denetlenmez); aynı hanede aynı satış yılında aynı fiş no ikinci kez girilemez *(2026-12-17, kullanıcı kararı)*.
* **Avans tutarına sınır yoktur;** onaylayan kişi hanenin güncel bakiyesini ve dönemin süt alacağını görerek karar verir. Avans cari hesaba **kasiyer ödediğinde** yazılır.
* Onaylanıp **7 gün içinde ödenmeyen avans** otomatik iptal olur (süre ayarlanabilir; süre N. günün sonunda, Türkiye saatiyle 23:59'da dolar), çiftçiye bildirim gider. Avans SMS'lerinde tutar yazmaz.
* Onaylayan (avans onay yetkisi olan), henüz ödenmemiş onaylı avansı gerekçeyle iptal edebilir. Ödenmiş avans yalnızca ayrı **"avans ödemesini geri al"** işlemiyle geri alınır (ters cari kayıt + kasaya giriş + avans durumu birlikte, gerekçe zorunlu); genel ters kayıt avans kayıtlarına uygulanmaz.
* Kasiyer veresiyeyi en çok 2 gün geriye girer; daha eskisini **muhasebe** açık dönem içinde girer (süt kaydındaki düzenle aynı).
* Avans iptalinde gerekçe yalnızca personel (onaylayan) iptalinde zorunludur; çiftçi kendi talebini gerekçesiz iptal eder.
* Kasada beklenen nakitten büyük avans ödemesi (elle çıkış gibi) **reddedilir**; önce kasaya giriş hareketi yapılır.
* **Kasa** yalnızca bu sistemin nakdini kapsar: gün açılış tutarı + avans ödemeleri + elle girilen giriş/çıkışlar; gün sonu sayımı farkı kaydeder. Alışveriş merkezinin peşin satışları mevcut uygulamada kalır.
* *(2026-12-15, kullanıcı kararları)* **Mobilde alışveriş/avans/kasa:** Kasa günü açma/kapama ve avans onayı **webde kalır**; mobilde kasanın yalnızca açık olup olmadığı ve beklenen nakit görünür.
* Mobil kasiyer ekranları (veresiye, avans ödeme) **internetsiz çalışmaz**; bağlantı yoksa ekran bunu söyler ve kayıt almaz.
* Çiftçi avans isterken güncel bakiyesini ve "Avans, ödendiğinde hesabınıza borç yazılır" notunu görür.

### Kimlik Doğrulama Ekleri

* TC kimlik no şifreli saklanır; arama için ayrıca HMAC hash tutulur. KVKK gereklilikleri (aydınlatma metni, açık rıza, log saklama süresi) planlanır.
* Push bildirim içeriğine kişisel veri konmaz. Süt bildiriminin push metninde **kg yazmaz** ("Yeni süt kaydınız var"); miktar yalnızca uygulama içinde görünür. *(2026-12-11, kullanıcı kararı)*

### Cihaz Tanıma ve Kilit

* Denemenin hesap sahibinden gelip gelmediği IP ile değil **tanınan cihaz** ile belirlenir (daha önce başarılı giriş yapılmış, cihaz belirteci iptal edilmemiş ve son 90 gün içinde görülmüş cihaz; çıkış yapılınca cihaz tanınmaz olur).
* Kilit kuralları yalnızca **tanınmayan cihazlardan** gelen denemelere uygulanır; hesap sahibi kendi tanınan cihazından kilitlenmez.
* Tanınmayan cihazdan başarısız denemelerde hesap sahibine uyarı bildirimi gönderilir.

### Üye Numarası

* Her hanenin mevcut alışveriş uygulamasındaki **üye numarası** hane tanımlayıcısıdır (tekil).
* Excel import eşleştirmesi üye numarası üzerinden yapılır.
