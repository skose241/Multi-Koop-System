# Oturum Notları

Bu dosya, her sohbetin sonunda Claude tarafından güncellenir. Amaç, bir sonraki sohbette kaldığımız yerden devam edebilmektir.
En yeni oturum en üstte yer alır.

**Format:** Tarih → Yapılanlar → Alınan kararlar → Açık konular / Sıradaki adımlar

---

## ▶ Bir sonraki sohbette İLK İŞ

1. **Durum (2026-12-17):** Faz 8 (su + makine rezervasyonu) 1. parça (backend + web) `faz-8-rezervasyon` dalında yazıldı, commit edildi ve GitHub'a gönderildi. **PR açılmadı**; kullanıcının tarayıcı denemesi bekleniyor (kullanıcı sonraya bıraktı).
2. **İlk iş:** kullanıcıya aşağıdaki "Faz 8 tarayıcı denemesi" adımlarını hatırlat. Sorun çıkarsa düzelt; "tamam" derse PR aç, CI yeşilse birleştir, sonra 2. parça (mobil) için yeni dal. Faz 7 (yem, gübre/ilaç, depo) ondan sonra.
3. Testler (2026-12-17): backend birim 594, entegrasyon 381 (15-54 dk sürer, arka planda çalıştır), web vitest 457, mobil 456.

**Telefonda çalıştırma:** artık Expo Go değil, telefonda kurulu kendi uygulamamız (EAS `development` derlemesi; proje `@skose241/multikoop-mobile`). Terminaller: API `dotnet run --project src/MultiKoop.Api --launch-profile http` (backend), `npm run telefon` (mobile), `npm run dev` (web). Yeni native paket eklenince yeniden derlemek gerekir: `npx eas-cli build --profile development --platform android`. `google-services.json` yalnızca bilgisayarda (`mobile/`) ve EAS değişkeninde; depo herkese açık olduğu için repoya konmaz. Firebase gizli anahtarı yalnızca Expo hesabında.

**Çalışma düzeni:** Ajan geliştirir → build/testleri ana oturumda tekrar çalıştırırım → reviewer → bulgular (kullanıcı kararı gerekirse sorarım) → düzeltme → reviewer kısa turu → PR. Her faz/parça ayrı dalda. **PR açma ve birleştirme Claude'da** (2026-12-10, kullanıcı kararı); testler ve CI yeşil olmadan birleştirilmez. Ajan raporlarını olduğu gibi kabul etme: bu oturumda ajanın "test gecikmesi" dediği ve reviewer'ın "teorik" dediği iki şey gerçek hataydı.

**Ortam:** Docker Desktop açık olmalı (`multikoop-db`, `127.0.0.1:5434`; açmak için `cd docker && docker compose up -d`; program yolu `C:\Users\koses\AppData\Local\Programs\DockerDesktop\`). Entegrasyon testleri: `MULTIKOOP_TEST_DB="Host=localhost;Port=5434;Database=multikoop_test;Username=multikoop;Password=multikoop_dev"`. dotnet çıktısı Türkçe; İngilizce için `DOTNET_CLI_UI_LANGUAGE=en`. Test telefonu: Samsung SM-A325F, Android 13, Multi-Koop deneme uygulaması kurulu. Demo hesaplar (yalnızca yerel, sahte): sistem sahibi TC `10000000146` / tel `5550000000`; personel TC'leri `NationalId.Complete("4000000"+i:00)` ile üretilir — süt toplayıcı `40000000396` / `5550000203`, veteriner `40000000532` / `5550000205` (kasiyer 200, muhasebe 201, YK 202, sucu 204 telefonlarıyla); çiftçiler `NationalId.Complete("3000000"+i:00)` / `555000010i`; OTP API konsolunda "SAHTE SMS" satırında. PIN repoya/notlara yazılmaz.

---

## 2026-12-17 — Oturum: Veresiyede fiş no zorunlu, Faz 8 1. parça (rezervasyon backend + web)

### Yapılanlar
* **Veresiyede fiş no zorunlu** (backend, web, mobil); tekillik "hane + fiş no + satış yılı" (`Faz6_VeresiyeFisNoYil`). Eski fişsiz kayıtlar olduğu gibi. Ara sıra düşen bir mobil avans testi düzeltildi. PR #14 `main`'e birleşti.
* **Faz 8 backend** (`Modules/Reservations`): havuz/kuyu/makine tanımları, müsaitlik, takvim, talep, onay (saat/kaynak değiştirerek de), red, iptal, operatör, gerçek kullanım + cari borç, düzeltme, "kullanılmadı", havuz durumu, süre dolumu işçisi, bildirimler. Migration'lar: `Faz8_Rezervasyon`, `Faz8_IncelemeDuzeltmeleri`.
* **Faz 8 web** (`web/src/features/reservations`): Talepler ve onay, takvim, Kullanım saatleri, havuz durumu, Kuyu/makine ve ayarlar; hakediş taslağında saati girilmemiş işler uyarısı.
* İki reviewer turu (backend; sonra web + backend düzeltmeleri); engelleyici bulgu yok, bulunanlar düzeltildi. İkinci turdan sonraki son düzeltmeleri ana oturum yaptı, onlar ayrıca incelenmedi (testler yeşil).

### Alınan kararlar (kullanıcı; ayrıntısı CLAUDE.md "Rezervasyon" ve "Diğer Modüller")
* Fiş no `1712-01` (gün+ay+sıra) biçiminde kabul edilir, biçim denetlenmez. Tutar klavyesi ve gece yarısı tarihi konuları kapandı.
* Saati çiftçi seçer, bekleyen talep saati tutar; ücret gerçekleşen saate göre; su tek fiyat, makine ayrı ayrı; su 4 saat / aynı kuyuda 10 gün; operatör onayda atanır; çiftçi iptali 12 saat kalana dek; çiftçi yalnızca "Dolu" görür.
* Dönem kapandıktan sonra girilen kullanım açık döneme yazılır. Aynı makinede hane başına en çok 2 açık iş. Saat ücreti olmayan kaynak onaylanamaz.

### Faz 8 tarayıcı denemesi (henüz YAPILMADI)
API ve web'i başlat (migration API açılırken uygulanır). Demo Sucu: `40000000464` / `5550000204`.
1. Sistem sahibi: Demo Sucu'ya ek olarak "Makine operatörü" rolünü ver (demo hesaplarda operatör yok).
2. YK: Kuyu, makine ve ayarlar'dan havuz, kuyu, makine ekle.
3. Sucu: takvimde en yakın boş saate Demo Çiftçi 1 adına 1 saatlik talep aç; onay **ücret olmadığı için reddedilmeli**.
4. Muhasebe: Fiyatlar'dan su ve makine saat ücretini gir.
5. Sucu: su talebini onayla; aynı haneye ertesi gün aynı kuyu -> 10 gün kuralı gerekçe istemeli; Demo Çiftçi 2'ye 5 saat -> 4 saat sınırı; makine talebi operatörsüz onaylanmamalı.
6. Rezervasyon başlayınca Kullanım saatleri'nden gerçek başlangıç 1 saat önce, süre yarım saat -> tutar saat ücretinin yarısı olmalı.
7. Muhasebe: Demo Çiftçi 1 cari dökümünde borcu gör.
8. Sucu: havuz "Yok" -> yeni talep kapanmalı, onaylı işler listelenmeli.
9. YK: "sınır aşıldı" süzgeci çalışmalı, işlem düğmesi olmamalı.

### Açık konular / Sıradaki adımlar
* Tarayıcı denemesi -> PR -> birleştirme -> **2. parça mobil**. Mobil kapsamı (kullanıcı onayladı): çiftçi boş saat seçme, talep, izleme, iptal; sucu/operatör bekleyen talepler, günün işleri, gerçek saat girişi, havuz durumu. Mobil API tipleri üretildi, ekran yok; `notificationTypes` içine `reservation.*` türleri eklenmeli.
* 10 gün kuralı kuyu bazında: bir hane aynı hafta her kuyudan ayrı ayrı su alabilir (kullanıcıya söylendi; sorun olursa tüm kuyulara genişletilir).
* Küçük: havuzdan etkilenen rezervasyonlar listesi 500 kayıtta sessizce kesiyor; `ApiProblem` OpenAPI şemasında `canOverride` vb. uzantılar yok (web elle okuyor); YK etkilenenler listesini göremiyor.
* Backend entegrasyon testleri bazen çok yavaş (15-54 dk); kesin neden bulunmadı, büyük olasılıkla bilgisayar yükü.
* Faz 10: production'da migration kullanıcısının `btree_gist` eklentisini kurma yetkisi gerekir.

---

## 2026-12-16 — Oturum: Faz 6 2. parça (mobil)

### Yapılanlar
* `faz-6-mobil` dalı açıldı; 2026-12-15 mobil kararları CLAUDE.md "Diğer Modüller"e işlendi.
* **Çiftçi ekranları:** ana sayfada Avans kartı, talep (tutar → özet → gönder), Avans taleplerim, gerekçesiz iptal, cari ekranında Tümü / Alışveriş / Avans / Süt süzgeci, avans bildirimleri.
* **Kasiyer ekranları:** veresiye girişi (bugün ve en çok 2 gün geri), Bugünkü satışlarım + gerekçeli iptal, onaylı avansı "Nakit verildi" ile ödeme, kasa durumu ve "Kasayı yeniden kontrol et". İnternetsiz çalışmaz.
* İki reviewer turu yapıldı; son hüküm "birleştirilebilir". Düzeltilen başlıca hatalar: bağlantı kopunca veresiyede çift borç, kasa webden açılınca telefonda "Öde"nin kilitli kalması, sonuçlanmış eski avans talebinin yeni talep açılmış gibi gösterilmesi.
* Kullanıcıya telefonda deneme adımları verildi; kullanıcı "tamam" deyip birleştirmeyi istedi.

### Claude'un seçtikleri (kullanıcıya söylendi)
* Tutarda nokta da kuruş ayırıcı sayılır ("12.50" = 12,50 TL); "1.250" binlik kalır.
* Kasa kapalı, önceki günden kalmış ya da nakit yetmiyorsa "Öde" kilitli kalır; kasa durumu alınamazsa karar sunucuya bırakılır.
* Avans bildirimi talep kimliği taşımadığı için dokununca tek talep değil Avans taleplerim açılır (en yeni üstte).
* Gönderim kimliği (`mobile/src/lib/pendingIds.ts`) istekten önce saklanır, yalnızca başarıda ya da kimlik çakışmasında silinir; yalnızca bellektedir.

### Açık konular / Sıradaki adımlar
* Backend'de istenirse: `GET /api/shop/credit-sales` için "yalnızca benim" süzgeci (şimdi telefona tüm kasiyerlerin satışı iniyor, istemcide süzülüyor); avans bildirimine talep kimliği; yalnızca `Credit.Sale.CreateAnyDate` izni olanın satış listesini görebilmesi.
* Önceki oturumlardan kalan küçük eksikler aşağıda, hâlâ geçerli.

---

## 2026-12-15 — Oturum: Faz 6 1. parça birleşti, mobil kapsamı konuşuldu

### Yapılanlar
* Kullanıcı web denemesini yaptı; PR #12 açıldı, CI yeşil, `main`'e birleşti.
* Mobil parçanın kapsamı konuşuldu; kod yazılmadı.

### Alınan kararlar (kullanıcı, Claude'un önerilerini kabul etti)
* Kasa günü açma/kapama **webde kalır**; mobilde yalnızca kasanın açık olup olmadığı ve beklenen nakit görünür.
* Avans onayı **webde kalır**.
* Kasiyer ekranları **internetsiz çalışmaz**; bağlantı yoksa ekran bunu söyler, kayıt almaz.
* Çiftçi avans isterken güncel bakiyesini ve "Avans, ödendiğinde hesabınıza borç yazılır" notunu görür; tutar sınırı yok.

### Mobil kapsamı (onaylandı)
* **Çiftçi:** ana sayfada Avans kartı (açık talebin durumu ya da "Avans iste"); tutar + özet + onayla talep (tek açık talep); Taleplerim (durum, red gerekçesi, son ödeme günü); beklemede veya onaylı ama ödenmemiş talebi gerekçesiz iptal; cari ekranında Tümü / Alışveriş / Avans / Süt süzgeci; avans bildirimine dokununca talebin açılması.
* **Kasiyer:** veresiye girişi (hane arama, tutar, fiş no, tarih; en çok 2 gün geri), kendi satışını aynı gün iptal; onaylı avans listesi ve "Nakit verildi" onayıyla ödeme; kasa günü açık değilse, önceki günden kalmışsa veya nakit yetmiyorsa nedeni açıkça yazılır.

### Açık konular / Sıradaki adımlar
* Teknik notlar (koda bakılarak): `/api/shop/credit-sales` listesi çiftçiye kapalı, çiftçi borçlarını cari dökümün `source` süzgecinden görür. `notificationTypes.ts` içinde avans bildirim türleri henüz yok. Mobil API tipleri 1. parçada üretildi.
* Bu notlar henüz commit edilmedi; mobil dalının ilk commit'ine eklenebilir.
* Önceki oturumdan kalan küçük eksikler aşağıda, hâlâ geçerli.

---

## 2026-12-12/13 — Oturum: Oturum üst sınırı, Expo token, Faz 6 (1. parça: backend + web)

### Yapılanlar
* Kullanıcı .NET güncellemesini ve eski Firebase dosyasının silinmesini tamamladı.
* **Refresh "yanıt kayboldu" üst sınırı:** `Auth:Refresh:LostResponseMaxDays = 7`; daha eski token sessizce reddedilir (çalınma sayılmaz, cihaz tanınır kalır). Testler eklendi, README ve CLAUDE.md güncellendi. PR #11 birleşti.
* **Expo push erişim anahtarı:** kullanıcı ortam değişkeni olarak tanımladı (`Push__ExpoAccessToken`); değer sohbete/repoya yazılmadı. Kullanıcı Enhanced Security ile push'un çalıştığını doğruladı.
* **Faz 6 planı ve kararları** üç soru turunda alındı, CLAUDE.md "Diğer Modüller"e işlendi.
* **Faz 6 backend** (backend-agent): `Modules/Shop` (veresiye), `Modules/Advance` (talep/onay/red/iptal/ödeme/ödemeyi geri alma, süre dolumu işçisi, ayarlar), `Modules/Cash` (gün aç/kapa, giriş/çıkış hareketi, raporlar); `SmsKind.Notice` (günlük kişi başı 5, kota dolarsa uygulama içi bildirime düşer); yeni izinler Cash.Day.Manage, Cash.Movement.Create, Cash.Report.View, Credit.Sale.CreateAnyDate; cari dökümde `source` filtresi ve `canReverse`; 3 migration (`Faz6_AlisverisAvansKasa`, `Faz6_AvansDuzeltmeleri`, `Faz6_VeresiyeTarihIzni`). `docs/roller-ve-izinler.md` güncellendi.
* **Faz 6 web** (web-agent): veresiye formu/listesi, avans detay ve talep ekranı, kasa ekranları (aç/kapa, hareket, avans ödeme; kuruş hesabı BigInt), Dönemler sayfasında avans süre ayarı, cari dökümde kaynak filtresi ve ters kayıt düğmesi. Mobil API tipleri yeniden üretildi.
* Üç reviewer turu; bulunan hatalar düzeltildi (son tur: dönem devri satırında yanlışlıkla çıkan "Ters çevir" düğmesi → `LedgerReversibility` saf sınıfı + 9 birim test).
* Commit'ler: 3d9de05, 671b806, 9745d22, fd1d29f, a4e899a. Dal gönderildi, CI yeşil. PR açılmadı (kullanıcının tarayıcı denemesi bekleniyor).

### Alınan kararlar (kullanıcı)
* Oturum üst sınırı 7 gün, sonrası sessiz red.
* Veresiye fiş toplamı; avansa tutar sınırı yok, onaylayan bakiye + süt alacağını görür; avans deftere ödenince yazılır.
* Onaylı ödenmemiş avans 7. günün sonunda (TR 23:59) düşer, süre ayarlanabilir; avans SMS'lerinde tutar yok.
* Onaylayan ödenmemiş onaylı avansı gerekçeyle iptal eder; ödenmiş avans yalnızca ayrı "avans ödemesini geri al" ile; genel ters kayıt avansa uygulanmaz.
* Kasada beklenen nakitten büyük avans ödemesi engellenir; kasa yalnızca bu sistemin nakdi.
* Kasiyer veresiyeyi en çok 2 gün geri girer, daha eskisini muhasebe açık dönemde girer.
* İptal gerekçesi yalnızca personel iptalinde zorunlu.

### Claude'un seçtikleri (kullanıcıya söylendi)
* Avans süre ayarı YK'nın dönem ayarı izniyle (Settlement.PeriodSettings.Manage); ödeme geri alma Ledger.Entry.Reverse izniyle; kasa raporunu muhasebe + YK görür.

### Açık konular / Sıradaki adımlar
* **Kullanıcının tarayıcı denemesi:** API'yi yeniden başlat (yeni migration + izin önbelleği). Demo personel: kasiyer `40000000082`/`5550000200`, muhasebe `40000000150`/`5550000201`, YK `40000000228`/`5550000202` (TC'ler hesapla üretildi, girişle doğrulanmadı). Demo veresiye/avans verisi yok, elle girilir. Deneme sırası: kasiyer gün aç → veresiye (aynı fiş no tekrarı) → muhasebe avans talebi + onay → kasiyer öde (kasa yetersizse engel, elle giriş sonra öde) → gün sonu kapanış → muhasebe eski tarihli veresiye + avans ödemesini geri al (kasa günü açık olmalı) → cari döküm kaynak filtresi → YK avans süre ayarı ve kasa raporları.
* Bilerek bırakılan küçük eksikler: orijinal kayıt dökümün başka sayfasındaysa ters kayıt satırında kaynak etiketi çıkmıyor; hiç dönem yokken çok eski tarihli veresiye (pratikte olası değil); yalnızca Credit.Sale.CreateAnyDate izni olan kullanıcı satış listesini göremiyor.
* Önceden kalanlar: telefondaki veri şifrelemesi (gerçek demo öncesi); `GetMyAnimal` tutar izni; süt düzeltme ucuna tekrar koruması; pasif hane için ayrı hata kodu; push test boşlukları.

---

## 2026-12-11 — Oturum: Faz 5 kapanışı (internetsiz süt toplama ve push bildirimleri)

### Yapılanlar
* Kullanıcı çiftçi ekranlarını telefonda denedi; PR #8 birleşti.
* **3A:** sunucuda toplayıcı paketi ucu; mobilde telefondaki SQLite kuyruğu, eşitleme, internetsiz açılış, toplama ekranları.
* İncelemelerde bulunup düzeltilen başlıca hatalar: yanıtı kaybolmuş kaydın silinebilmesi; saat değişince yanlış güne kayıt; reddedilen kaydın iz bırakmadan kapanması; bağlantı yokken kaydın kilitlenmesi.
* Kullanıcı 3A'yı telefonda denedi, "tamam" dedi; PR #9 birleşti.
* **3B (push):** bildirimle aynı transaction'da kuyruk, Expo'ya gönderim ve sonuç takibi; metin bildirim türünden üretilir; telefon kaydı tanınan cihaza bağlı (çıkışta kesilir); mobilde izin, dokununca ekran açma, Ayarlar'da uyarı. Kullanıcı telefonda denedi, "tamam" dedi; sunucu kayıtları da uyuştu. PR #10 ile birleşti.
* Kullanıcı Firebase projesini ve Expo hesabını açtı, gizli anahtarı Expo'ya yükledi (`4a51aa7e62` ile başlayan seçili). Deneme uygulaması EAS bulutunda derlendi.

### Alınan kararlar
* Kullanıcı: mevcut sade tasarımla devam; hane listesi telefona iner (ad + üye no); çakışmada sunucu geçerli; süt push metninde kg yok (CLAUDE.md'de).
* Kullanıcı: deneme uygulaması Expo bulutunda derlenir.
* Claude: depo herkese açık olduğu için `google-services.json` repoya konmadı (kullanıcıya söylendi).
* Claude'un seçtikleri, kullanıcıya söylendi, ayrıca onay alınmadı: "Anladım" öncesi "Muhasebeye söylediniz mi?" sorusu; saat şüpheliyse tarih sorusu; bağlantı yokken gönderim denenmemesi.

### Açık konular / Sıradaki adımlar
* Bağlantısız "Yine de bu telefondan çık" sunucuya ulaşmaz; o telefona bir süre genel metinli push gelebilir.
* Expo'ya gönderim için erişim belirteci (`Push:ExpoAccessToken`) yayından önce açılmalı.
* Telefondaki hane adları ve kg kayıtları şifresiz; gerçek verili demodan önce şifreleme kararlaştırılmalı.
* Süt kaydı izni kaldırılan kişinin telefonunda bekleyen kayıt kalırsa ekranına ulaşamaz (nadir).
* Pasif hane hatası sunucuda genel `conflict` koduyla dönüyor; ayrı kod istemci metnini netleştirir.
* Kullanıcıya önerildi, yapıldığı bilinmiyor: `9a7670a3f9` ile başlayan eski Firebase anahtarını Google'da iptal etmek ve `C:\Proje` içindeki dosyasını silmek.
* Yayından/demodan önce: zayıf ağ oturum kuralına üst süre (öneri 7 gün); .NET 10.0.12 → en az 10.0.16; `GetMyAnimal` tutar izni; süt düzeltme ucuna tekrar koruması.
* Push'ta bilinen küçük test boşlukları: kişi adının metne eklenmesini yakalayan test yok; dinleyici temizliği sınanmıyor.
* Entegrasyon testleri aynı test veritabanında iki koşu olarak çalıştırılmamalı (birbirinin verisini siler).

---

## 2026-12-10 — Oturum: Faz 4 kapanışı, Faz 5 mobil giriş ve çiftçi ekranları

### Yapılanlar
* **Faz 4 kapanışı:** kullanıcı Faz 3–4 ekranlarını tarayıcıda denedi, demo veteriner verisi test edildi; bulunan iki kusur (açılış sırası, istek günlüğü) düzeltildi. Güvenlik duyurusu çıkan paketler yamalı sürümlere sabitlendi. PR #5'i kullanıcı, PR #6'yı Claude birleştirdi.
* **Faz 5, 1. parça (PR #7, birleşti):** Expo uygulama iskeleti, TC + PIN girişi, ilk giriş / PIN'imi unuttum, PIN değiştirme, çıkış, "Bağlantı yok" ekranı; CI'a Mobile işi; `npm run telefon` / `npm run baglan` kısayolları. Kullanıcı telefonda denedi, oturum API yeniden başlayınca da korundu.
* **Faz 5, 2. parça (dal `faz-5-ciftci-ekranlari`, PR yok):** ana sayfa, süt, cari hesap, hayvanlar, fiyatlar, bildirimler (salt okunur).
* Yol boyunca yakalanan hatalar: kart yüklenirken dokunuşun karşılıksız kalması; PIN değişirken oturumun kapanması ya da çıkıştan sonra dirilmesi; dönem yokken yanıltıcı "Bakiye yok"; kapalı dönemdeki kesintinin düzeltmesinin özet satırında ters işaretle görünmesi (web + mobil).

### Alınan kararlar
* PR açma ve birleştirmeyi Claude yürütür (kullanıcı).
* Zayıf ağda yanıtı kaybolan oturum yenilemesi çalınma sayılmaz (kullanıcı; kural CLAUDE.md'de).
* Faz 5 sırası: önce giriş + çiftçi ekranları, sonra internetsiz süt toplama + push (kullanıcı).
* Claude'un seçtikleri, kullanıcıya söylendi, itiraz gelmedi ama ayrıca onay da alınmadı: alt menü yerine ana sayfa kartları; mobil cari hesapta en yeni kayıt üstte (web aynı); çiftçinin aldığı para "Borç" değil "Ödeme alındı".

### Açık konular / Sıradaki adımlar
* Yukarıdaki telefonda deneme → PR → birleştirme → Faz 5'in 3. parçası.
* **Yayından önce konuşulacak:** zayıf ağ oturum kuralında süre sınırı yok; çalınan eski anahtar, çiftçi uygulamayı açana kadar fark edilmeyebilir. Öneri: ör. 7 günlük üst sınır.
* Hayvan ayrıntısı ucu (`GetMyAnimal`) tutar/ödeme bilgisini yalnızca hayvan görme izniyle de döndürüyor. Bugün iki izin aynı rolde olduğu için sorun yok (mobil tutarı gizliyor); izinler ayrılırsa sunucuda da ayrılmalı.
* Bilgisayardaki .NET 10.0.12 en az 10.0.16'ya güncellenmeli (güvenlik); sunucuda da.
* Önceki oturumlardan: veteriner işlem düzeltmesi ve süt güzergah düzenlemesinde sunucu sürüm kontrolü yok (son yazan kazanır, geçmiş korunur); bildirim saklama kuralı ve DB kullanıcı ayrımı Faz 10'da.

---

## 2026-12-09 — Oturum: Faz 3 web, Faz 4 (veteriner), test altyapısı

### Yapılanlar
* **Faz 3 web** (süt takip ekranları) yazıldı, reviewer bulguları düzeltildi (güzergah düzenlemede eşzamanlı değişiklik uyarısı, Enter ile çift gönderim, Excel indirme dosya adı vb.). Backend'e güzergah seçenekleri ucu ve günlük listede hane sayısı eklendi. PR #4 açıldı, kullanıcı birleştirdi.
* **Dalgalı auth testleri** kök nedeniyle düzeltildi (paylaşılan test DB'sinde kalan kuyruk işleri, büyüyen audit tablosunda tesadüfi eşleşme, zamanlama testi).
* **Faz 4 veteriner** backend + web yapıldı: hayvan kaydı, üye dışı müşteri, fiyat listesi, işlem/düzeltme/iptal, elden kısmi ödeme ve dağıtım, gelir takibi, yaklaşan kontroller, hatırlatma, çiftçi "Hayvanlarım". İki backend reviewer turu + kısa tur, bir web turu; bulgular düzeltildi. PR #5 açık.
* **Docker boyutu:** 2,1 GB'ın 1,6 GB'ı şişmiş test DB'siydi (19.600 test kullanıcısı, 3,7 milyon bildirim). Test DB sıfırlandı; entegrasyon paketi artık her koşuda test DB'sini kendisi sıfırlıyor (adı `_test` ile bitmeyen DB'ye dokunmaz). Kullanılmayan imajlar silindi (pgadmin, postgres:16-alpine, hello-world). Test süresi ~11 → ~6 dk. Geliştirme DB'si 10 MB.

### Alınan kararlar
* Veteriner kararları CLAUDE.md "Veteriner" bölümünde: birden çok veteriner, her biri yalnızca kendi kayıtlarını görür; üye dışı müşteri; kısmi ödeme; bir gün önce uygulama içi hatırlatma (SMS yok); serbest metinler audit'e yazılmaz; üye dışı müşterinin hayvanı korumalı, notlar veterinere özel; satılan hayvanda yeni sahip önceki tedavi geçmişini tutarsız görür (müşteri döneminde açıklama da gizli).
* Fazla ödeme yok; ödemesi olan işlem önce ödeme iptal edilmeden iptal edilemez. Formu değiştirip aynı istekle yeniden gönderme çift kayıt yerine uyarı verir.
* Bildirim saklama kuralı (ör. okunmuş + 6 aydan eski bildirimler silinir) Faz 10'a eklendi.

### Açık konular / Sıradaki adımlar
* PR #5 (Faz 4) birleştirme kararı kullanıcıda.
* Faz 3–4 ekranlarının tarayıcıda denenmesi (demo hesaplar yukarıda). Not: Faz 3 notlarında süt toplayıcı TC'si yanlış verilmişti, doğrusu `40000000396`.
* Faz 5 (mobil temel).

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
- Su: örnek dosyadaki "maks 15 saat" aylık sınırdı, kullanılmıyor (2026-12-17 netleşti; tek seferde 4 saat).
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
