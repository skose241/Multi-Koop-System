# Roller ve İzinler

> Durum: **Kararlar alındı (2026-12-04).** Faz 1'de bu belgeye göre kodlanır. Sonraki fazların bölümleri o fazlar başlarken gözden geçirilir. Değişiklik gerekirse önce bu belge güncellenir, sonra kod.

## Temel İlkeler

1. **İzin tabanlı yapı:** Yetki kontrolü her zaman **izin** üzerinden yapılır (örn. `Milk.Record.Create`), asla rol adı üzerinden yapılmaz. Rol yalnızca bir **izin paketidir**.
2. **İzinler sonradan değiştirilebilir** (CLAUDE.md): Rollerin izin paketleri ve kişilere atanan roller panelden değiştirilebilir. Değişiklik anında etkili olur (izinler sunucu önbelleğinden okunur, değişince önbellek temizlenir).
3. **Bir kişi birden fazla role sahip olabilir.** İzinleri, rollerinin izinlerinin birleşimidir. Çalışanlar aynı zamanda çiftçidir.
4. **Kendi hanesi (👤):** Sisteme giren her hane sorumlusu, ek bir role gerek olmadan **kendi hanesinin** kayıtlarını görür ve kendi hanesi adına talep oluşturur. Çalışan rolleri bunun üzerine eklenir.
5. **Kapsam:** İzinler "kendi hanesi" (👤) ile "tüm haneler" (✅) arasında ayrılır.
6. **Kendi talebini onaylama serbesttir:** Yetkisi olan çalışan kendi hanesinin talebini onaylayabilir. Bu kayıtlar "kendi talebini onayladı" olarak işaretlenir ve yönetim kurulu filtreleyebilir.
7. **Kim adına:** Çalışanlar, yetkileri dahilinde hane adına işlem yapabilir. Her işlemde işlemi yapan kullanıcı ve adına yapılan hane ayrı ayrı kaydedilir.
8. **İşlem kaydı (audit):** Veri değiştiren her işlemde kim yaptı, kimin adına yaptı, ne zaman, eski/yeni değer saklanır. Kayıtlar silinemez ve düzenlenemez.
   * **KVKK istisnası:** Ad, telefon gibi kişisel alanlar değiştiğinde yalnızca "değişti" bilgisi yazılır (kim, ne zaman, hangi alan); eski/yeni değer yazılmaz. TC hiç yazılmaz. Mali değerler eski/yeni değerleriyle tam yazılır.
9. **Kilitli dönem:** Kapanmış dönemdeki mali kayıtlar değiştirilemez; düzeltme sonraki döneme düzeltme kaydı olarak girilir.

## Roller

| Rol | Kısa tanım | Arayüz |
| --- | --- | --- |
| **Hane sorumlusu (çiftçi)** | Rol değil, temel kullanıcı. Kendi hanesinin kayıtlarını görür, talep oluşturur. | Mobil |
| **Kasiyer** | Alışveriş merkezinde veresiye satışları girer, onaylanmış avansı kasadan öder, kasa girdi/çıktısını yapar. | Web + mobil |
| **Sucu** | Su rezervasyon taleplerini alır/onaylar, kuyu ve havuz su durumunu takip eder. | Web + mobil |
| **Süt toplayıcı** | Sabah/akşam süt toplar, okunan değeri kaydeder, kendi girdiği yanlış değeri düzeltir. | Mobil |
| **Makine operatörü** | Makine hizmet taleplerini onaylar, makineleri hizmette kullanır, kullanım saatini girer. | Web + mobil |
| **Depocu** | Depo siparişlerinin teslimini yapar, stok giriş/çıkışını kaydeder. | Web + mobil |
| **Muhasebe** | Bedel ve fiyatları günceller, avansı onaylar, hakedişi hazırlar, çiftçiye ödemesini yapar, mali düzeltmeleri yapar. | Web |
| **Yönetim kurulu** | Tüm mali verileri ve raporları görür, hakedişi onaylar, kooperatif kurallarını (dönemler, su/makine sınırları) belirler. | Web + mobil |
| **Veteriner** | Kendi yaptığı işlemleri (hayvan, ilaç, ücret) kaydeder, ödendi/ödenmedi takibini yapar. | Web + mobil |
| **Sistem sahibi** | Sistemi yöneten ayrı aktör. Kullanıcı/rol yönetimi ve teknik ayarlar. | Web |

## İzin Matrisi

İşaretler: ✅ = tüm haneler · 👤 = yalnızca kendi hanesi · boş = yok

Kısaltmalar: **Hane** = hane sorumlusu (her kullanıcı), **Kas** = Kasiyer, **Su** = Sucu, **Süt** = Süt toplayıcı, **Mak** = Makine operatörü, **Dep** = Depocu, **Muh** = Muhasebe, **YK** = Yönetim kurulu, **Vet** = Veteriner, **SS** = Sistem sahibi

### Haneler ve Kullanıcılar (Faz 1)

| İzin | Hane | Kas | Su | Süt | Mak | Dep | Muh | YK | Vet | SS |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Hane/üye bilgilerini görme | 👤 | ✅ ¹ | ✅ ¹ | ✅ ¹ | ✅ ¹ | ✅ ¹ | ✅ | ✅ | ✅ ¹ | ✅ |
| Hane ekleme/düzenleme, sorumlu değişimi (TC + telefon) | | | | | | | ✅ | | | |
| Excel'den üye içe aktarma | | | | | | | ✅ | | | |
| Haneyi pasifleştirme | | | | | | | | ✅ | | ✅ |
| Günlük OTP (SMS) kotasını sıfırlama | | | | | | | ✅ | | | |
| Hane bildirim kanalını değiştirme (Uygulama/SMS) | 👤 | | | | | | ✅ | | | |
| Kullanıcı açma/pasifleştirme, mali olmayan rol atama ³ | | | | | | | | | | ✅ |
| Mali rol atama/kaldırma ³ | | | | | | | | ✅ | | |
| Rol izin paketlerini düzenleme (mali olmayan izinler) ⁴ | | | | | | | | | | ✅ |
| Rol izin paketlerinde mali izinleri düzenleme ⁴ | | | | | | | | ✅ | | |
| İşlem kayıtlarını (audit) görme | | | | | | | | ✅ | | ✅ ² |

¹ Yalnızca işlem yaparken haneyi seçebilecek kadar bilgi: ad, üye no. TC ve telefon görünmez.
² Sistem sahibi yalnızca teknik kayıtları görür (giriş, rol değişikliği vb.).
³ **Mali rol:** en az bir mali izin içeren rol (rol adına değil, izin içeriğine bakılır). Mali rolleri yalnızca yönetim kurulu atar/kaldırır. Sistem sahibi rolüne sahip bir kullanıcıya mali rol **hiçbir şekilde** atanamaz.
⁴ Bir rol paketine mali izin eklemek o rolü mali rol yapar; bu yüzden mali izinleri paketlere yalnızca yönetim kurulu ekler/çıkarır. Sistem sahibinin kullandığı bir role mali izin eklenemez.

### Cari Hesap, Fiyatlar ve Hakediş (Faz 2)

| İzin | Hane | Kas | Su | Süt | Mak | Dep | Muh | YK | Vet | SS |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Cari hesap dökümünü görme | 👤 | | | | | | ✅ | ✅ | | |
| Fiyat ve işlem bedeli girme | | | | | | | ✅ | | | |
| Açılış bakiyesi içe aktarma | | | | | | | ✅ | | | |
| Hakedişi hazırlama (taslak) | | | | | | | ✅ | | | |
| Hakedişi onaylama ve dönemi kilitleme | | | | | | | | ✅ | | |
| Çiftçiye ödemeyi kaydetme | | | | | | | ✅ | | | |
| Raporlar ve dışa aktarma | | | | | | | ✅ | ✅ | | |
| Cari hesap kaydını ters çevirme (mali düzeltme) | | | | | | | ✅ | | | |
| Hakediş dönem başlangıç gününü belirleme | | | | | | | | ✅ | | |

**Fiyatlar herkese açıktır:** fiyat listesi, geçmişi ve grafiği giriş yapmış **her kullanıcıya** (rolü ya da hanesi olmayan personel ve sistem sahibi dahil) izin gerekmeden gösterilir; bunun için ayrı bir izin yoktur. Fiyat girme ve henüz yürürlüğe girmemiş sürümü iptal etme "Fiyat ve işlem bedeli girme" iznine bağlıdır. Yeni fiyat en erken **yarın** için girilir; yürürlüğe girmiş fiyat değiştirilmez ve iptal edilemez.

### Süt (Faz 3)

| İzin | Hane | Kas | Su | Süt | Mak | Dep | Muh | YK | Vet | SS |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Süt kayıtlarını görme | 👤 | | | ✅ | | | ✅ | ✅ | | |
| Süt kaydı girme | | | | ✅ | | | | | | |
| Kendi girdiği kaydı **aynı gün** düzeltme | | | | ✅ | | | | | | |
| Herhangi bir kaydı düzeltme (kilitsiz dönemde) | | | | | | | ✅ | | | |
| Güzergah tanımlama, hane ve toplayıcı atama | | | | | | | ✅ | | | |

Faz 3 notları *(2026-12-08, 2026-12-09 güncellemesi)*: Süt izinleri **mali olmayan** izinlerdir (kg bilgisi) — **istisna: `Herhangi bir kaydı düzeltme` (CorrectAny) MALİ izindir** (geçmiş kaydı değiştirmek hakedişi değiştirir); bu yüzden yalnızca mali rollerde (muhasebe) bulunur, sistem sahibi gibi mali izin yasaklı rollere verilemez ve sistem sahibinin izin beyaz listesinde yoktur. `Süt kaydı girme` mali değildir. Tutar ve fiyat süt ekranlarında yalnızca `Cari hesap dökümünü görme` iznine sahip olana gösterilir (çiftçi kendi hanesinin tutarını, muhasebe ve yönetim kurulu hepsini görür; süt toplayıcı kg dışında mali veri görmez). **Mutabakat raporu** (dönem bazında hane başına kg, süt alacağı, kesintiler, hakediş; Excel dışa aktarma) `Raporlar ve dışa aktarma` iznine bağlıdır (muhasebe + yönetim kurulu). **Düzeltme:** süt toplayıcı yalnızca kendi girdiği kaydı ve yalnızca **süt toplama günü VEYA kaydı sisteme girdiği gün** (Türkiye günü) içinde düzeltir; her iki durumda da toplama günü bugün-2 veya daha yeni olmalıdır (dünkü kayıt bugün girildiyse bugün düzeltilir; dün girildiyse bugün düzeltilemez; bugün-3 toplama günü hiç düzeltilemez); başka toplayıcının kaydını da düzeltemez; muhasebe dönem kilitlenene kadar tüm kayıtları düzeltir; kapalı dönemde düzeltme yoktur. Gerekçe zorunludur. **Geriye dönük kayıt:** toplayıcı en fazla **2 gün öncesine** (ayarlanabilir, `Milk:MaxBackdateDays`) kadar kayıt girebilir; daha eski tarihli kaydı yalnızca CorrectAny sahibi (muhasebe) girebilir — bu nedenle CorrectAny sahibi kayıt uçlarını da kullanabilir. Aynı UUID ile idempotent tekrar sınırdan etkilenmez (her zaman "zaten vardı" döner). Muhasebenin girdiği kayıtlar "güzergah dışı" sayılmaz; girişi yapan kişi kayıt ayrıntısında görünür. Pasif hanenin süt kaydı girilemez. Süt toplayıcı hane listesinde yalnızca üye no, ad ve güzergah sırasını görür (TC/telefon yok). Süt kaydına ait cari kayıt, cari hesap ekranından değil **süt düzeltmesiyle** düzeltilir. **Toplayıcı paketi** (`GET /api/milk/collector-package`, internetsiz toplama; `Süt kaydı girme` izni): toplayıcının güzergahları, tüm aktif hanelerin yalnızca üye no + adı ve son `maxBackdateDays` günün tüm süt kayıtları tek istekle iner; TC, telefon, bakiye, tutar/fiyat ve başka toplayıcının kimliği/istemci UUID'si pakette yoktur (kendi kayıtlarında `recordedByMe` + `clientId` vardır), `canCorrect` kayıt ayrıntısıyla aynı kuraldan gelir.

### Veteriner (Faz 4)

| İzin | Hane | Kas | Su | Süt | Mak | Dep | Muh | YK | Vet | SS |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Hayvan kaydı ve küpe no | 👤 (görme) | | | | | | | | ✅ | |
| Veteriner işlemlerini görme | 👤 | | | | | | | | ✅ | |
| Veteriner işlemi girme/düzeltme | | | | | | | | | ✅ | |
| Ödeme kaydı (elden ödeme) | | | | | | | | | ✅ | |
| Veteriner fiyat listesi yönetimi | | | | | | | | | ✅ | |
| Üye dışı müşteri kaydı | | | | | | | | | ✅ | |
| Gelir takibi (veteriner) | | | | | | | | | ✅ | |

Faz 4 notları *(2026-12-09)*: **Veteriner mali roldür:** işlem, ödeme, fiyat listesi, müşteri ve gelir izinlerinin hepsi MALİ izindir (yalnızca yönetim kurulu atar; sistem sahibi rolüne verilemez); yalnızca hayvan kaydı (`Hayvan kaydı ve küpe no`) mali değildir. **Veteriner kayıtlarını yönetim kurulu, muhasebe, kasiyer ve sistem sahibi GÖREMEZ** — izin matrisinde bu satırlarda yalnızca Hane (👤) ve Vet sütunları vardır. İzin "tümü" (✅) olsa bile veteriner YALNIZCA kendi girdiği işlem, ödeme, müşteri ve fiyat kalemlerini görür/değiştirir (kapsam sunucuda veteriner kimliğine göre uygulanır); yani bu izinler başka bir role (örneğin yanlışlıkla yönetim kuruluna) eklense bile başkasının kaydı görünmez. **Hayvan kayıtları veterinerler arasında ortaktır** (küpe numarası tekil); **üye dışı müşteriye ait hayvan korumalıdır:** güncelleme, durum ve sahip değişikliği yalnızca müşteriyi kaydeden veterinere açıktır, sahip bilgisi yalnızca ona görünür (diğerlerine yalnızca "üye dışı müşteri" bayrağı). **Hayvan notları veterinere özeldir** (herkes yalnızca kendi notunu görür). **Satılan hayvan:** yeni sahip hane hayvanın önceki tedavi geçmişini (tarih, işlem açıklaması, ilaç adı ve miktarı) görür; tutar, fiyat, ödeme durumu, iç not ve önceki sahip bilgisi görünmez. **Üye dışı müşteri:** ad + telefon (+ isteğe bağlı köy/not); girişi yoktur, yalnızca kaydı oluşturan veteriner görür; telefon listelerde maskeli, ayrıntıda açıktır. **Çiftçi (👤):** kendi hanesinin hayvanlarını ve hanesine yazılmış TÜM veteriner işlemlerini (birden çok veterinerden) görür; veterinerin iç notunu, ödeme yöntemini/notunu ve iptal edilmiş işlemleri görmez. **Cari hesap ayrıdır:** veteriner işlemleri ve ödemeleri cari hesap defterine yazılmaz, hakedişi ve mutabakatı etkilemez; ödeme elden alınır, ödenen/kalan tutar işlem bazında izlenir. **Audit:** serbest metinler (açıklama, iç not, gerekçeler, notlar, hayvan adı) audit kaydına hiç yazılmaz; ayrıca veteriner komutlarının işlem kayıtları yönetim kurulu ve sistem sahibinin audit görünümünde YER ALMAZ (içerik: müşteri, tutar, hayvan); veterinerin kendi geçmişi işlem düzeltme geçmişinden okunur. **Ödeme:** işlemlere tamamen dağıtılır, fazla ödeme (alacak bakiyesi) kabul edilmez.

### Alışveriş, Avans, Yem, Gübre/İlaç, Depo (Faz 6–7)

| İzin | Hane | Kas | Su | Süt | Mak | Dep | Muh | YK | Vet | SS |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Veresiye satış girme | | ✅ | | | | | | | | |
| Veresiye satışı 2 günden eski tarihle girme (açık dönem içinde) | | | | | | | ✅ | | | |
| Avans talebi oluşturma | 👤 | ✅ | | | | | ✅ | | | |
| Avans onaylama | | | | | | | ✅ | | | |
| Onaylanmış avansı ödeme | | ✅ | | | | | | | | |
| Kasa gününü açma ve kapatma (gün sonu sayımı) | | ✅ | | | | | | | | |
| Kasaya elle giriş/çıkış kaydetme | | ✅ | | | | | | | | |
| Kasa günlerini ve hareketlerini görme | | ✅ | | | | | ✅ | ✅ | | |
| Yem/gübre/ilaç/depo siparişi oluşturma | 👤 | | | ✅ ³ | | ✅ | ✅ | | | |
| Depo stoğunu görme | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | |
| Stok giriş/çıkış, teslim edildi işaretleme | | | | | | ✅ | ✅ | | | |
| Sipariş dönemlerini tanımlama | | | | | | | | ✅ | | |

Faz 6 notları *(2026-12-12)*: **Veresiye** fiş toplamı olarak girilir (ürün/barkod yok); hane aktif olmalı, tarih bugün ya da (kasiyer için) en çok 2 gün geri olmalı ve açık dönemde olmalı; **muhasebe (`Credit.Sale.CreateAnyDate`, süt kaydındaki "her kaydı düzeltme" düzeniyle aynı; mali izin) açık dönemdeki herhangi bir tarihe veresiye girebilir** (kapalı döneme girilemez, gelecek tarih girilemez); aynı hanede aynı fiş no ikinci kez girilemez (iptal edilen fişin numarası yeniden kullanılabilir). Kasiyer yalnızca kendi girdiği satışı aynı gün (Türkiye saati) iptal eder; sonrasını ve muhasebenin girdiği satışları "Ters kayıt" izniyle muhasebe iptal eder. Veresiye iptali ve genel ters kayıt yolu aynı dönem kuralını kullanır (orijinal dönem açıksa ters kayıt o döneme, kilitliyse güncel döneme). **Avans:** tutar sınırı yoktur; onaylayan hanenin güncel bakiyesini, dönemin süt alacağını ve henüz kapanmamış önceki dönemlerin özetini görür. Hanenin tek açık (beklemede/onaylı) talebi olur. Talebi açan kişi ya da hanenin kendisi beklemede/onaylı avansı iptal eder; **onay yetkisi (`Advance.Approve`) olan, henüz ödenmemiş ONAYLI avansı gerekçeyle (zorunlu) iptal edebilir** (çiftçiye bildirim gider; kendi talebi/hanesi ise "kendi talebini onayladı" mantığıyla audit'e işaretlenir). Onaylayan talebi kendisi açtıysa ya da talep kendi hanesine aitse "kendi talebini onayladı" işaretlenir ve listede süzülür. **Cari hesaba yalnızca kasiyer ödediğinde yazılır** (kategori Ödeme, nakit, kaynak Avans; hanenin bakiyesini ve hakedişi düşürür); açık kasa günü yoksa (`cash_day_not_open`), açık gün bugüne ait değilse (`cash_day_stale`: önce önceki günü kapatın) ya da kasadaki beklenen nakit avans tutarından azsa (`cash_insufficient`: önce kasaya giriş hareketi yapın) ödeme reddedilir. **Ödenmiş avans yalnızca ayrı "avans ödemesini geri al" işlemiyle geri alınır:** ters cari kayıt + kasaya giriş + avans durumu (Reversed) tek işlemde, gerekçe zorunlu; **izin olarak mevcut `Ledger.Entry.Reverse` (muhasebe) kullanılır, yeni izin açılmadı**; açık ve bugüne ait kasa günü gerekir; çift geri alma engellenir. Genel ters kayıt avans kayıtlarına uygulanmaz (409). **Süre:** onaylanıp N gün (varsayılan 7) içinde ödenmeyen avans otomatik iptal olur; süre onay gününden (Türkiye saati) itibaren N. günün sonunda (23:59) dolar, ertesi günün 00:00'ında dolmuştur; bildirimdeki tarih bu son gündür. Süre ayarını **Settlement.PeriodSettings.Manage** izni olan yönetim kurulu belirler. Onay, red, süre dolumu ve personelin iptali çiftçiye hane kanalına göre bildirilir: SMS tercihli haneye SMS (günlük kota 5); **SMS metinlerinde tutar ve red gerekçesi yazmaz, push metninde de tutar yoktur** (tutar ve gerekçe yalnızca uygulama içi bildirimde görünür). SMS gönderim anında kota dolmuşsa ya da gönderim kalıcı olarak başarısız olursa aynı bildirim uygulama içine (push dahil) yazılır. **Kasa** yalnızca bu sistemin nakdidir: gün açılış sayımı + avans ödemeleri (otomatik çıkış) + avans ödemesi geri almaları (otomatik giriş) + elle giriş/çıkış (açıklama zorunlu); tek fiziksel kasa olduğundan aynı anda tek açık gün vardır; açılış tutarının önceki kapanış sayımından farkı kaydedilir ve gün raporunda görünür (engel değildir); elle çıkış beklenen nakitten büyük olamaz (`cash_insufficient`); gün sonu sayımında beklenen/sayılan/fark kaydedilir, kapanan gün ve hareketler değişmez. Üç kasa izni de MALİ izindir (kasiyer işletir; muhasebe ve yönetim kurulu yalnızca görür).

³ Yem siparişi bugün süt toplayıcıların defterine yazdırılıyor; süt toplayıcı hane adına yem siparişi girebilir.

### Rezervasyon: Su ve Makine (Faz 8)

| İzin | Hane | Kas | Su | Süt | Mak | Dep | Muh | YK | Vet | SS |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Su rezervasyon talebi | 👤 | | ✅ | | | | | | | |
| Su talebini onaylama/reddetme, havuz durumu | | | ✅ | | | | | | | |
| Makine hizmet talebi | 👤 | | | | ✅ | | | | | |
| Makine talebini onaylama, kullanım saati girme | | | | | ✅ | | | | | |
| Kuyu/makine ve sınır kurallarını tanımlama | | | | | | | | ✅ | | |

Faz 2 notları *(2026-12-08)*: **Mali düzeltme** her zaman ters kayıtla yapılır (kayıt silinmez/değiştirilmez); ters kayıt şimdiki açık döneme yazılır, orijinal kilitli dönemde olsa bile. **Dönem başlangıç günü** kooperatif kuralıdır (yönetim kurulu); değişiklik yalnızca henüz oluşmamış dönemleri etkiler. **Hakediş görünümü** (dönem listesi, taslak/sonuç) `Cari hesap dökümünü görme` (✅), `Hakedişi hazırlama` ya da `Hakedişi onaylama` izninden biriyle görülür; sistem sahibinde bu izinlerin hiçbiri yoktur.

Faz 8 notları *(2026-12-17)*: Yeni izin eklenmedi; mevcut `Water.*` / `Machine.*` ve `Reservations.Rules.Manage` izinleri kullanılır. Çiftçi (hane sütunu, `.Own`) yalnızca kendi hanesi için talep açar ve sınırları **aşamaz**; personel `householdId` vererek başka hane adına talep açar ve sınırı (üst süre, ara süre) yalnızca **gerekçe yazarak** aşar, kayıt "sınır aşıldı" olarak işaretlenir ve süzülebilir (çakışma hiçbir yolla aşılamaz). Personel kendi hanesi için aşarsa ayrıca "kendi talebi" işareti düşer. Onay/red/operatör atama ve havuz durumu `.Approve` izniyle; kuyu ve makine ayrı izinlerdir (sucu makineyi, makine sorumlusu kuyuyu onaylayamaz). Makine onayında operatör zorunludur; operatör adayı `Machine.Approve` iznine sahip aktif kullanıcıdır. Kendi talebini/hanesini onaylama Avans'taki gibi işaretlenir ve süzülebilir. Çiftçi müsaitlikte yalnızca "dolu" aralıkları görür (kim olduğu, durum ve gerekçe görünmez); ret/iptal gerekçeleri yalnızca uygulama içi bildirimde yer alır, SMS ve push'ta yer almaz. Su/makine cari kayıtları genel ters kayıtla düzeltilemez; düzeltme ve "kullanılmadı"ya geri alma kullanım girişi izniyle (ilgili `.Approve`) ve gerekçeyle yapılır.

Faz 8 inceleme notları *(2026-12-17)*: **Yönetim kurulu** (`Reservations.Rules.Manage`) su ve makine rezervasyonlarının takvimini, listesini, ayrıntısını ve düzeltme geçmişini (aşım ve "kendi talebini onayladı" süzgeçleri dahil) **salt okur** görür; hiçbir işlem yetkisi (talep, onay, red, iptal, kullanım girişi, düzeltme, operatör) kazanmaz. **Makinede açık talep sınırı:** bir hane aynı makinede en çok 2 açık (geçerli bekleyen ya da onaylı, bitişi gelecekte) işe sahip olabilir (yönetim kurulu değiştirir); çiftçi aşamaz, çalışan gerekçeyle aşar ve kayıt "sınır aşıldı" olarak işaretlenir. **Onayda gerekçe:** onaylayan saat/kaynağı değiştirip yeni bir ihlal doğurursa, eski gerekçe yalnızca ihlal türü değişmediyse ve şiddeti artmadıysa korunur; aksi halde onaylayan kendi gerekçesini yazar ve aşımı yapan o olur. **Geç girilen kullanım:** kullanım gününün dönemi kapandıysa çalışan yine de kullanım saatini girebilir; borç açık döneme "geç girilen kullanım" olarak yazılır (gerçek tarih ve o günün fiyatı korunur). Hakediş taslağı, dönemde bitmiş ama kullanımı girilmemiş onaylı rezervasyonları uyarı olarak listeler (hakediş görme izni olan görür; onayı engellemez). Havuz durumunu kimin değiştirdiği ve notu ile kaynak iç notu yalnızca personele (Water.Request/Water.Approve/Machine.*/Rules.Manage) döner.

## Alınan Kararlar (2026-12-04)

1. **Rol izin paketlerini sistem sahibi düzenler.** Her değişiklik audit'e düşer; yönetim kurulu bu kayıtları görebilir.
2. **Sistem sahibi mali verileri göremez.** Yalnızca teknik yönetim yapar; matriste mali izinlerin hiçbiri yoktur. Sunucu, sistem sahibi rolüne mali izin eklenmesini reddeder. Ayrıntı: karar 5.
3. **Yönetim kurulu veteriner kayıtlarını göremez.** Veterinerin işi kooperatiften ayrıdır; kayıtları yalnızca veteriner ve ilgili hane görür.
4. **Hakediş:** muhasebe hazırlar, **yönetim kurulu onaylar**, dönem kilitlenir; sonraki düzeltmeler yeni döneme düzeltme kaydı olarak girer.
5. **Sistem sahibi için sert yasak** *(2026-12-04, reviewer bulgusu sonrası)*: Sistem sahibi rolüne sahip kullanıcıya mali rol atanamaz (kendisi de, başkası da atayamaz). Sistem sahibi mali rol atayamaz; mali rolleri yönetim kurulu atar. İşlem kayıtlarında rol ve kişi adları açıkça görünür.
6. **Hane ekleme/düzenleme, sorumlu değişimi ve Excel'den üye aktarma yalnızca muhasebede.** Sistem sahibi haneleri görür ama değiştiremez (bir hanenin sorumlusunu değiştirip o hanenin mali verisine ulaşmasın diye).
7. **Sistem sahibi rolünün izinleri sınırlıdır:** bu role yalnızca matristeki SS sütununda yer alan izinler eklenebilir (beyaz liste); kullanıcı ve rol yönetimi izinleri bu rolden hiçbir zaman çıkarılamaz (sistemin yönetilemez hâle gelmesi engellenir).
8. **Pasif kullanıcı yalnızca açık "yeniden aktifleştir" işlemiyle açılır;** hane sorumlusu yapma veya Excel aktarımı gibi dolaylı yollar pasif hesabı açmaz, hata verir.
9. **Sistem sahibi rolüne sahip bir kullanıcının bütün rollerinin toplamı** SS beyaz listesini aşamaz *(2026-12-05, reviewer bulgusu sonrası)*. SS'li kullanıcıya beyaz liste dışı izin içeren bir rol atanamaz; böyle bir kullanıcının taşıdığı role beyaz liste dışı izin eklenemez.
10. **Mali rolü olan personel iki adımda açılır:** sistem sahibi personeli rolsüz açar, yönetim kurulu mali rolü atar. **Veteriner mali rol olarak kalır** (yalnızca yönetim kurulu atar).
