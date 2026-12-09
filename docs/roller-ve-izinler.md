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

Faz 3 notları *(2026-12-08, 2026-12-09 güncellemesi)*: Süt izinleri **mali olmayan** izinlerdir (kg bilgisi) — **istisna: `Herhangi bir kaydı düzeltme` (CorrectAny) MALİ izindir** (geçmiş kaydı değiştirmek hakedişi değiştirir); bu yüzden yalnızca mali rollerde (muhasebe) bulunur, sistem sahibi gibi mali izin yasaklı rollere verilemez ve sistem sahibinin izin beyaz listesinde yoktur. `Süt kaydı girme` mali değildir. Tutar ve fiyat süt ekranlarında yalnızca `Cari hesap dökümünü görme` iznine sahip olana gösterilir (çiftçi kendi hanesinin tutarını, muhasebe ve yönetim kurulu hepsini görür; süt toplayıcı kg dışında mali veri görmez). **Mutabakat raporu** (dönem bazında hane başına kg, süt alacağı, kesintiler, hakediş; Excel dışa aktarma) `Raporlar ve dışa aktarma` iznine bağlıdır (muhasebe + yönetim kurulu). **Düzeltme:** süt toplayıcı yalnızca kendi girdiği kaydı ve yalnızca **süt toplama günü VEYA kaydı sisteme girdiği gün** (Türkiye günü) içinde düzeltir; her iki durumda da toplama günü bugün-2 veya daha yeni olmalıdır (dünkü kayıt bugün girildiyse bugün düzeltilir; dün girildiyse bugün düzeltilemez; bugün-3 toplama günü hiç düzeltilemez); başka toplayıcının kaydını da düzeltemez; muhasebe dönem kilitlenene kadar tüm kayıtları düzeltir; kapalı dönemde düzeltme yoktur. Gerekçe zorunludur. **Geriye dönük kayıt:** toplayıcı en fazla **2 gün öncesine** (ayarlanabilir, `Milk:MaxBackdateDays`) kadar kayıt girebilir; daha eski tarihli kaydı yalnızca CorrectAny sahibi (muhasebe) girebilir — bu nedenle CorrectAny sahibi kayıt uçlarını da kullanabilir. Aynı UUID ile idempotent tekrar sınırdan etkilenmez (her zaman "zaten vardı" döner). Muhasebenin girdiği kayıtlar "güzergah dışı" sayılmaz; girişi yapan kişi kayıt ayrıntısında görünür. Pasif hanenin süt kaydı girilemez. Süt toplayıcı hane listesinde yalnızca üye no, ad ve güzergah sırasını görür (TC/telefon yok). Süt kaydına ait cari kayıt, cari hesap ekranından değil **süt düzeltmesiyle** düzeltilir.

### Veteriner (Faz 4)

| İzin | Hane | Kas | Su | Süt | Mak | Dep | Muh | YK | Vet | SS |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Hayvan kaydı ve küpe no | 👤 (görme) | | | | | | | | ✅ | |
| Veteriner işlemlerini görme | 👤 | | | | | | | | ✅ | |
| Veteriner işlemi girme/düzeltme | | | | | | | | | ✅ | |
| Ödendi/ödenmedi işaretleme | | | | | | | | | ✅ | |

### Alışveriş, Avans, Yem, Gübre/İlaç, Depo (Faz 6–7)

| İzin | Hane | Kas | Su | Süt | Mak | Dep | Muh | YK | Vet | SS |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Veresiye satış girme | | ✅ | | | | | | | | |
| Avans talebi oluşturma | 👤 | ✅ | | | | | ✅ | | | |
| Avans onaylama | | | | | | | ✅ | | | |
| Onaylanmış avansı ödeme | | ✅ | | | | | | | | |
| Yem/gübre/ilaç/depo siparişi oluşturma | 👤 | | | ✅ ³ | | ✅ | ✅ | | | |
| Depo stoğunu görme | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | |
| Stok giriş/çıkış, teslim edildi işaretleme | | | | | | ✅ | ✅ | | | |
| Sipariş dönemlerini tanımlama | | | | | | | | ✅ | | |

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
