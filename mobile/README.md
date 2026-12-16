# Multi-Koop Mobil

Çiftçi ve çalışan uygulaması (Expo SDK 58, React Native, React Navigation, React Native Paper).
Ekranlar: giriş (TC + PIN), ilk giriş / PIN'imi unuttum (SMS kodu), ana sayfa, ayarlar (PIN değiştir, çıkış), çiftçi ekranları, süt toplama, avans ve veresiye.
Uygulama Expo Go içinde çalışır; özel native modül yoktur. Önce Android hedeflenir.

## Telefonda çalıştırma (USB ile)

1. Telefonda USB hata ayıklamayı açın, telefonu bağlayın (`adb devices` ile görünmeli).
2. Backend'i `http://localhost:5080` adresinde başlatın.
3. Telefondan bilgisayara portları yönlendirin:

   ```bash
   adb reverse tcp:5080 tcp:5080   # API
   adb reverse tcp:8081 tcp:8081   # Metro
   ```

4. Bağımlılıkları kurun ve başlatın:

   ```bash
   cd mobile
   npm ci
   npx expo start --localhost --android   # ya da: npm run android
   ```

   3. ve 4. adımın kısayolu: `npm run telefon`. Kablo çıkıp takılırsa yönlendirmeler silinir ("Something went wrong"
      hatası); başka bir terminalde `npm run baglan` yazıp uygulamayı yeniden açın. Metro yanıt vermiyorsa terminalde
      metin seçili kalmış olabilir (Windows süreci dondurur): terminale tıklayıp Esc'e basın.

   Telefonda Expo Go (SDK 58) yüklü olmalıdır. Çalışma bitince Metro'yu kapatın (Ctrl+C).

## API adresi

`EXPO_PUBLIC_API_BASE_URL` ile verilir (`.env.example` dosyasına bakın; yerelde `.env.local` kullanın, repoya girmez).

- Geliştirme: boşsa `http://localhost:5080` kullanılır (`adb reverse` ile telefondan erişilir).
- Üretim derlemesi: değişken zorunludur ve `https://` ile başlamalıdır; eksik ya da `http://` ise uygulama açılışta hata ekranı gösterir.

## Oturum ve gizlilik

- Mobil, belirteç modunu kullanır (web'deki `X-Auth-Mode: cookie` gönderilmez).
- Access token yalnızca bellektedir. Refresh ve cihaz belirteci `expo-secure-store` içindedir; tüm depo işlemleri tek sıraya alınır (yavaş bir yazma, sonradan istenen temizliğin önüne geçemez).
- Refresh her kullanımda döner; yeni belirteç kalıcı yazılmadan eskisi bırakılmaz. Aynı oturumdaki eşzamanlı yenilemeler tek isteği paylaşır.
- **Oturum sayacı (epoch):** giriş, çıkış ve sunucunun oturumu bitirmesi sayacı artırır. Uçuştaki refresh/istek/`/api/me` yanıtları başladıkları oturum bittiyse uygulanmaz (belirteç yazılmaz, yeni oturum sonlandırılmaz, eski kullanıcının bilgisi gösterilmez).
- Yalnızca 401/403 oturumu bitirir. Ağ hatası, 5xx, 429 ve **depo okuma hatası**nda oturum korunur ("Bağlantı yok" / "Giriş yapılamadı" ekranı; nedene göre metin değişir). Depo okuma hatasında bir kez daha denenir, hiçbir şey silinmez.
- Refresh isteğinin zaman aşımı 8 sn'dir; ağ hatası/zaman aşımında AYNI belirteçle en çok 1 otomatik tekrar yapılır (sunucu aynı belirteci 30 sn tolere eder). 4xx/5xx'te otomatik tekrar yoktur.
- Çıkış: uçuştaki refresh beklenir, sunucuya `logout` en güncel belirteçle gönderilir (sunucu cihaz tanımasını da iptal eder), sonra yerel belirteçler ve önbellek silinir. Sunucuya ulaşılamazsa ya da depo okunamazsa oturum korunur; "Yine de bu telefondan çık" (ve "Bağlantı yok" ekranındaki "Bu telefondan çık") yalnızca yerel temizlik yapar, sunucudaki oturum bir süre açık kalabilir.
- PIN değişti ama yeni belirteçler saklanamazsa yerel oturum biter ve girişte "PIN'iniz değişti" bilgisi gösterilir; yanıt ağda kaybolursa "PIN değişmiş olabilir" denir.
- PIN, OTP, TC ve belirteçler loglanmaz; AsyncStorage kullanılmaz. Android yedeklemesi kapalıdır (`allowBackup: false`).

## İlk giriş / PIN'imi unuttum (OTP)

- İki adım: (1) TC + telefon, (2) kod + yeni PIN. İkinci adımda Android geri tuşu, kenar hareketi ve başlıktaki ok önce birinci adıma döner; girilenler ve bekleme sayacı korunur.
- Yeni kod için 60 sn bekleme (sunucudaki `ResendCooldownSeconds` ile aynı) hem birinci hem ikinci adımda uygulanır. Süre içinde aynı kişi için "Kodum var" ile yeniden SMS istemeden ikinci adıma dönülebilir. TC/telefon değişirse eski istek kullanılmaz (yeni kod istenir).

## Çiftçi ekranları (Faz 5B)

Hepsi salt okunur; hane `/api/me` içindeki `householdId`'dir. Gezinme **ana sayfa kartlarıyla** yapılır (alt sekme yok):
tek ekranda özet + gidilecek yer bir arada olur, izne bağlı hedefler kartın görünmesiyle doğal olarak gizlenir.

| Ekran       | Not                                                                                                                                                                             |
| ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Ana sayfa   | Bakiye (yazıyla alacak/borç), bugünkü süt, yaklaşan veteriner kontrolü, hayvanlar, fiyatlar, bildirimler. Her kartın kendi yüklenme/hata durumu vardır.                         |
| Süt         | Ay seçici, günlük liste, ay toplamı, son 7 gün grafiği, kayıt ayrıntısı ve düzeltme geçmişi. Kayıt yoksa "Kayıt yok" yazılır, 0 yazılmaz. Tutar yalnızca `includesAmounts` ise. |
| Cari hesap  | Dönem özeti + sayfalı kalem listesi; önceki dönemler `balance.previous`'tan (`/api/settlement` kullanılmaz).                                                                    |
| Hayvanlar   | Liste (durum filtresi), ayrıntı, yaklaşan kontroller, işlemlerim. Önceki sahiplik dönemi tutarsız gösterilir.                                                                   |
| Fiyatlar    | Kalem listesi + geçmiş ekranında basamaklı grafik ve okunur liste.                                                                                                              |
| Bildirimler | Liste, tek/tümünü okundu yapma, türe göre ilgili ekrana gitme; bilinmeyen tür düz gösterilir.                                                                                   |

İzinler: süt `Milk.Record.View.Own`, cari `Ledger.View.Own`, hayvanlar `Vet.Animals.View.Own`, işlemler/kontroller `Vet.Records.View.Own`.
Hanesi olmayan kullanıcıya kısa açıklama + fiyatlar ve bildirimler gösterilir.

**Biçim ve saat.** Hermes'in `Intl` desteğine güvenilmez: `src/lib/format.ts` (1.234,50 ₺ / 12,5 kg) ve `src/lib/turkeyTime.ts`
(Türkiye = sabit UTC+3) kendi yazılmıştır ve test edilir. "Bugün", ay sınırları telefonun saat diliminden bağımsız Türkiye saatine göredir.
İstemci para/kg hesabı yapmaz; sunucunun değerleri gösterilir (API sayıları `number | string` gelebilir).

**Yenileme.** Uygulama öne gelince ve bağlantı dönünce bayat veri yenilenir (AppState → focusManager, NetInfo → onlineManager).
Yenileme hatasında eski veri ekranda kalır, "Son güncelleme: SS:DD" uyarısı çıkar. Önbellek diske yazılmaz; çıkışta silinir.

**PIN değişimi.** `beginCredentialChange()` (src/api/client.ts): değişim sürerken sorgular iptal edilir, yeni istekler bekler,
eski belirteçle alınan 401 oturumu bitirmez; yeni belirteçle bir kez tekrar denenir.

**İnceleme düzeltmeleri.**

- PIN değişimi: oturum sayacı değişim BAŞINDA alınır; yanıt gelene kadar çıkış/başka kullanıcı girişi olduysa belirteç yazılmaz ve "değişti" gösterilmez. Eski oturumdan kalan değişim yeni oturumun isteklerini bekletmez.
- Bakiye kartı: şimdiki dönem yoksa "Son dönem bakiyesi" (yoksa "Henüz dönem yok"); kapanmamış önceki dönem ayrı satırda gösterilir ve bakiyeye eklenmez.
- Sonsuz kaydırmada sayfalar arası yinelenen kayıtlar tek yapılır; yenileme sürerken sonraki sayfa istenmez.
- Süt: son 7 gün grafiği ay listesinden bağımsız kendi isteğini atar; yalnızca içinde bulunulan ayda görünür.
- "Bugün", Türkiye gece yarısında ve uygulama öne gelince güncellenir (`useTurkeyToday`).
- Zayıf ağ: GET zaman aşımı 12 sn; ağ hatasında sorgu tekrar denenmez, 5xx en çok 1 kez denenir.
- Grafik etiketleri yazı ölçeğinden bağımsız (`maxFontSizeMultiplier`), dar ekranda yalnızca gün numarası; yan yana düğmeler dar ekranda alt alta geçer.
- Testlerde `react-native-gifted-charts` düz bileşenle değiştirilir (kütüphane, kapanışta temizlenmeyen animasyon zamanlayıcıları başlatıp Jest ortamı kapandıktan sonra hata verir); QueryClient testte `gcTime: Infinity` ile açılır, `forceExit` kullanılmaz.

Yeni paketler: `expo-sqlite`, `expo-crypto` (UUID), `react-native-gifted-charts`, `react-native-svg`, `expo-linear-gradient` (grafik bağımlılığı),
`@react-native-community/netinfo`, `tslib` (gifted-charts için).

## Avans ve veresiye (Faz 6)

Kod: `src/features/advance/`, `src/features/shop/`. Yeni paket yok (yeniden EAS derlemesi gerekmez).

**Çiftçi** (`Advance.Request.Own`, hane gerekir):

| Ekran       | Not                                                                                                                                                                                            |
| ----------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Avans kartı | Ana sayfada: açık talebin durumu ve tutarı, yoksa "Avans iste".                                                                                                                                |
| Avans iste  | Tutar (+ isteğe bağlı not) -> özet -> gönder. Güncel bakiye (`balanceCardModel`) ve "ödendiğinde borç yazılır" notu görünür. Tek açık talep: açık talep varken form yerine o talep gösterilir. |
| Taleplerim  | Sayfalı, en yeni üstte: durum, tutar, tarih, red gerekçesi, onaylıysa **son ödeme günü**, `canCancel` ise gerekçesiz iptal. Her açılışta sunucudan taze okunur.                                |
| Cari hesap  | Tümü / Alışveriş / Avans / Süt süzgeci (dökümün `source` parametresi). Dönem özeti süzgeçten bağımsız dönem toplamıdır; süzgeçteyken ekran bunu yazar.                                         |

- Liste ve talep her zaman kişinin KENDİ `householdId`'si ile istenir: `/api/advance/requests` personele tüm hanelerin taleplerini döner.
- `expiresAt` o günün BİTİŞİdir (ertesi günün 00:00'ı); gösterilen gün son gündür (`advanceDates.ts`).
- Bildirimler `advance.approved|rejected|expired|cancelled`: listeden ve push'a dokununca Taleplerim açılır (bildirim talep kimliği taşımaz); avans sorguları tazelenir.

**Kasiyer** (hanesi olmasa da ana sayfada kartlar görünür; **internetsiz çalışmaz**: bağlantı yoksa ekran söyler, gönderme kapalıdır, kuyruğa kayıt alınmaz):

| Ekran              | Not                                                                                                                                                                                                                                                                         |
| ------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Veresiye satış     | `Credit.Sale.Create` ya da `Credit.Sale.CreateAnyDate`. Hane arama (aktif haneler), fiş toplamı, fiş no, açıklama, tarih (bugün, dün, 2 gün önce; daha eskisini muhasebe girer) -> özet -> kaydet.                                                                          |
| Bugünkü satışlarım | Sunucu tüm kasiyerlerin satışlarını döner ve "benim" süzgeci yoktur; kişinin kendi bugün girdikleri istemcide süzülür. `canCancel` ise gerekçeli (en az 3 karakter) iptal. Yalnızca `CreateAnyDate` izni olan bu listeyi görmez (sunucu 403 verirdi).                       |
| Avans ödemesi      | `Advance.Payout`. Onaylı avanslar (`status=Approved`), "Nakit verildi" onayıyla ödeme. Kasa durumu (`Cash.Report.View`/`Cash.Day.Manage`/`Cash.Movement.Create` varsa): kapalı, önceki günden kalmış ya da nakit yetmiyorsa nedeni ve "kasa işlemi web panelinden" yazılır. |

Kasa günü açma/kapama, kasa hareketi ve avans onayı mobilde yoktur (web panelinde).

**Para.** `src/lib/money.ts`: giriş Türkçe ("1.250,50"); "1250.50" ya da "12.5" gibi belirsiz girişler sessizce çevrilmez, hata verir. Karşılaştırma ve toplama kuruş (`BigInt`) ile.

**Çift gönderim.** Talep, veresiye ve ödeme istemci UUID'si taşır (`useClientRequestId`, `useKeyedRequestIds`): ağ hatasından sonra aynı veriyle tekrar AYNI kimlik gider, veri değişince ya da başarıdan sonra yenisi. Ağ hatasında "kaydedilmedi" denmez; sonucun belirsiz olduğu ve tekrar denemenin güvenli olduğu yazılır. Çift dokunuş tek istek üretir (`useSubmitGuard`).

## Süt toplama (internetsiz çalışma)

`Milk.Record.Create` izni olan kullanıcıya ana sayfada "Süt toplama" kartı çıkar (hanesi olmasa da). Kod: `src/offline/` (veri, eşitleme),
`src/features/collect/` (ekranlar).

**Telefon veritabanı** (`expo-sqlite`, `multikoop-offline.db`; WAL + `synchronous=FULL` + `secure_delete=ON`; çıkışta `wal_checkpoint(TRUNCATE)`). Sürümlü şema (`PRAGMA user_version`, her sürüm tek
transaction, geri alınır; uygulamadan yeni sürümlü veritabanına dokunulmaz). Tablolar: `package` (kullanıcı başına son paket: haneler, güzergahlar,
sunucu kayıtları, sınırlar, saat farkı), `queue` (kayıt kuyruğu), `offline_profile` (userId + ad), `meta`. Kg her yerde **metin**; toplam tamsayı gramla
hesaplanır. TC, telefon, PIN ve belirteç buraya yazılmaz (belirteçler `expo-secure-store`'da kalır). Kuyruk her zaman `userId` ile süzülür.
Aynı kullanıcı + hane + gün + sağım için tekil dizin vardır (çift dokunuş ikinci satırı veritabanı seviyesinde reddeder).

**Eşitleme** (`syncEngine.ts`): kayıt önce SQLite'a yazılır, ancak sonra "kaydedildi" denir. Tetikleyiciler: kayıt sonrası, bağlantı dönünce, uygulama
öne gelince, oturum doğrulanınca, "Şimdi gönder". Aynı anda tek tur çalışır (sürerken gelen istek bir tur daha ister); başarısızlıkta 15 sn -> 5 dk artan
aralıkla yinelenir (yalnızca uygulama açıkken). Parçalar `maxBatchSize`'ı aşmaz. Gönderimden hemen önce satır "gönderilmeye başlandı" diye kalıcı
işaretlenir; yanıtı kaybolan istek AYNI `clientId` ve AYNI veriyle tekrarlanır (sunucu `AlreadyExisted` döner). Sonuçlar `clientId` ile eşleşir.

| Sonuç                                                             | Satıra ne olur                                                                                                                                                      |
| ----------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Created / AlreadyExisted                                          | Sunucu kaydı yerel görünüme işlenir, kuyruktan çıkar                                                                                                                |
| Conflict                                                          | "Sorunlu": iki değer görünür, sistemdeki geçerli kalır, "Anladım" kapatır; kaydı siz girdiyseniz "Düzeltmeye git"                                                   |
| Error: `price_not_defined`, `internal_error`                      | Bekler (neden görünür), yeniden denenir                                                                                                                             |
| Error: `milk_backdate_limit`, `period_closed`, pasif hane…        | "Sorunlu" + "Muhasebeye söyleyin"                                                                                                                                   |
| Error: bilinmeyen kod                                             | "Sorunlu" + "Tekrar gönder" (kaybolmaz)                                                                                                                             |
| Ağ yok / 5xx / 429 / **kodsuz 400, 422** / sözleşmeye uymayan 200 | Satırlar "gönderilmeye başlandı" kalır (sunucuya yazılmış olabilir), değiştirilemez; tekrar aynı veriyle gider. Kodsuz 400/422 (proxy, captive portal) ret sayılmaz |
| 401 / 403 (gövdesiz de olabilir)                                  | İstek işlenmedi: kuyruk aynen kalır, işaret kalkar; oturum gelince gönderilir                                                                                       |
| Tüm istek 400 / 413 / 422 (kodlu)                                 | Parça ikiye bölünür; tek kalan bozuk satır "sorunlu" olur (bir bozuk satır diğerlerini engellemez, döngü olmaz)                                                     |
| Yanıtta bulunmayan satır                                          | Bekleyen kalır                                                                                                                                                      |

Gönderim, yalnızca sunucunun kimliğini doğruladığı kullanıcı için (`verifiedUser`, `/api/me` sonrası) ve oturum sayacı (`sessionEpoch`) değişmediyse
yapılır; her parçadan önce kontrol edilir. Oturum/kullanıcı değişirse eski kullanıcının satırları yeni belirteçle gönderilmez. Gönderilmeye
başlanmamış satırın kg'ı değiştirilebilir ve silinebilir (koşullu `UPDATE ... WHERE send_started = 0`; gönderime başlama yarışı veritabanında kapanır).
Gönderilmeye başlanmış satır sonuç gelene kadar değiştirilemez.

**Sonucu bilinmeyen satır** (`maybe_written`): bir deneme ağ/5xx/bozuk yanıtla bitince satır kalıcı olarak "sunucuda yazılı olabilir" işaretlenir. Bu
işaret, o `clientId` için sunucudan KESİN sonuç (Created/AlreadyExisted/Conflict/Error) gelene kadar kalkmaz: sonraki bir 400/401/403 işareti sıfırlamaz,
"Tekrar gönder" sıfırlamaz, satır silinemez/değiştirilemez; yalnızca `AlreadyExisted` ile kapanır. Böyle bir satır tek başına 400 alırsa "sorunlu"
görünür ve "Sisteme yazılmış olabilir; muhasebeye kontrol ettirin" der. Bağlantı kesin yoksa (NetInfo `isConnected === false`) istek denenmez ve satır
işaretlenmez; bağlantı bilinmiyorsa denenir. Toplu sonuçlar tek transaction'da işlenir (satır başına savepoint: bir satırın yazılamaması diğerlerini
kaybettirmez). "Anladım": sistemde aynı değer varsa sormadan kapanır; diğer tüm durumlarda hane/gün/sağım/miktar gösterilip "Muhasebeye söylediniz mi?" sorulur.

**Saat.** Paketteki `serverTime`'dan (telefon - sunucu) fark saklanır; "bugün", varsayılan sağım (14:00'e kadar sabah) ve `measuredAt` düzeltilmiş
saatle hesaplanır, gece yarısı (Türkiye) geçince gün güncellenir. Düzeltilmiş "şimdi"den ileride kalan `measuredAt` gönderilmez (alan isteğe bağlı).
**Telefon saati güvenliği.** Paket inince |telefon - sunucu| > 5 dk ise ya da telefon saati, son görülen saatten (`meta`: paket, kayıt, öne gelme)
2 dk'dan fazla geriye gittiyse saat "şüpheli" sayılır: üstte "Telefonun saati yanlış. Ayarlardan otomatik tarih ve saati açın, sonra listeyi
yenileyin." çıkar ve yeni kayıttan önce "Bugün 10 Aralık 2026 Perşembe mi?" sorulur (uygulama açılışı ve gün başına bir kez; "Hayır" kaydetmez, yazılan
değer ekranda kalır). "Hayır" sonrası internet yoksa gerçek gün listeden seçilebilir (kayıt ayrıca yeniden onaylanır). Yeni paket indirilince yeniden değerlendirilir. Giriş ekranı tarihi gün adıyla gösterir; bugünün sağımı saatle uyuşmuyorsa
("Şu an akşam. Sabah sağımına yazıyorsunuz.") uyarır. Liste, sağımı elle seçilmediyse saate göre kendiliğinden izler. "1.250" gibi belirsiz miktar
("1,25 kg mı demek istediniz?") sorulur; "12.5" ve "1,250" sorulmaz.

İstemci eşikleri `src/offline/limits.ts` içindedir ("alışılmadık yüksek" değer: hanenin son kayıtlarının en büyüğünün 2 katı; kayıt yoksa 200 kg).

**İnternetsiz açılış.** Açılışta ağ/sunucu hatası olur, saklı refresh belirteci vardır ve telefonda bu kullanıcının profili (süt toplama izniyle) varsa
"Bağlantı yok" yerine yalnızca toplama ekranları açılır (`status: 'offline'`, üstte "İnternet yok. Kayıtlar telefonda saklanıyor."). Güvenli depo
hatasında geçilmez. Her 20 sn, bağlantı dönünce ve uygulama öne gelince oturum sessizce yenilenir; yenilenince açık bir toplama formu varsa
(`holdOffline`) normal moda geçiş, form kapanana kadar bekler (yazılan değer kaybolmaz). Profil, `/api/me` sonrası yazılır; izin kalkarsa, çıkışta ve
401/403'te silinir (internetsiz moddayken oturum reddedilirse giriş ekranında nedeni ve "Telefondaki kayıtlarınız silinmedi" yazar). Girişte önceki kullanıcının paketi/profili, yeni belirteç yazılmadan önce silinir. **Çıkışta paket ve profil silinir, gönderilmemiş kayıtlar kalır**; bekleyen kayıt varsa çıkış (Ayarlar, "Bağlantı yok",
internetsiz mod) sayıyla uyarır.

Testlerde yerel veritabanı sahte değil **gerçek SQLite**'tır: Node'un `node:sqlite` modülü (`src/test/nodeSqlite.ts`) `RawDb` arayüzüne bağlanır, Jest'te
`expo-sqlite` bu uyarlayıcıyla değiştirilir (`jest.setup.ts`). CI Node 26 kullanır.

## API kodu (Orval)

Tipler, TanStack Query hook'ları ve Zod şemaları `../backend/openapi/multikoop.json` dosyasından üretilir ve **elle düzenlenmez**:

```bash
npm run generate:api   # çıktı: src/api/generated/
```

Backend OpenAPI'si değişince komutu çalıştırıp çıktıyı commit'leyin; CI çıktının güncel olduğunu denetler.

## Komutlar

| Komut                  | Açıklama                           |
| ---------------------- | ---------------------------------- |
| `npm start`            | Metro'yu başlatır (`--localhost`)  |
| `npm run android`      | Başlatır ve Android'de açar        |
| `npm run typecheck`    | TypeScript denetimi                |
| `npm run lint`         | ESLint + Prettier denetimi         |
| `npm run format`       | Prettier ile biçimlendirir         |
| `npm test`             | Jest (jest-expo + Testing Library) |
| `npm run generate:api` | Orval ile API kodunu üretir        |

## Testler

`npm test` ağa çıkmaz: `fetch` ve `expo-secure-store` sahtelenir (`src/test/`). Kapsam: API adresi kuralları, istemci
yenileme mantığı (tek uçuş, 401/403 ile bitiş, ağ hatasında korunma, dönen belirtecin saklanması, 8 sn zaman aşımı ve tek tekrar,
depo okuma hatası), oturum geçiş yarışları (çıkış/başka kullanıcı girişi sırasında uçuştaki yanıtlar, yavaş depo yazması),
giriş, OTP akışı ve geri tuşu, çıkış, PIN değiştirme, PIN doğrulaması, önbellek ayrımı; süt toplama için `src/offline/*.test.ts` (şema/migration,
kuyruk, eşitleme motoru) ve `src/features/collect/*.test.tsx` (ekranlar, internetsiz açılış, çıkış, düzeltme).

## Push bildirimleri

**Akış.** Sunucuda her uygulama içi bildirimle aynı transaction'da `push_outbox` satırı yazılır; `PushBackgroundWorker` Expo Push API'ye gönderir
(hata olursa en çok 5 deneme), 15 dk sonra sonucu sorar ve uygulamanın silindiği telefonu unutur. Metin bildirim **türünden** üretilir (`PushText`):
kg, tutar ve tarih push'ta yazmaz. Okunmuş ve 24 saatten eski bildirimin push'u gitmez.

**Telefon kaydı** (`src/push/`). Oturum doğrulanınca izin istenir ve `POST /api/notifications/push-device` çağrılır. Kayıt, girişte verilen cihaz
belirtecine bağlıdır: çıkış, PIN değişimi ya da sorumlu değişimi cihazı iptal edince push da kesilir. PIN değişince yeni cihaz belirteciyle yeniden
kaydedilir. Bağlantısız "Yine de bu telefondan çık" sunucuya ulaşmaz: o telefona, başka biri giriş yapana kadar (genel metinli) push gelebilir.

**Kurulum.** Expo Go (Android) uzaktan push desteklemez; kendi deneme derlememiz gerekir. Expo Go'da (`npm run telefon:go`) push kodu hiç yüklenmez.

1. `google-services.json` bu klasöre konur (depoya girmez; depo herkese açık). Bulut derleme için EAS'a dosya değişkeni olarak eklenir:
   `npx eas-cli env:set development --name GOOGLE_SERVICES_JSON --type file --value ./google-services.json --visibility sensitive`
2. `npx eas-cli login`, `npx eas-cli init`; çıkan proje kimliği `app.json` > `extra.eas.projectId` alanına yazılır (yoksa push kapalı kalır).
3. Firebase gizli servis anahtarı **yalnızca** Expo hesabına yüklenir: `npx eas-cli credentials` > Android > Google Service Account > FCM V1.
4. `npx eas-cli build --profile development --platform android`; çıkan APK telefona kurulur. Sonra `npm run telefon` bu uygulamayı açar.

Sunucu günlüğünde `InvalidCredentials` ya da `MismatchSenderId` görünürse 3. adımdaki anahtar eksik ya da başka projenindir.

### Avans ve veresiye: düzeltmeler (Faz 6 inceleme)

- Tutar girişi: virgül varsa Türkçe biçim ("1.250,50"); virgül yokken tek nokta + 1-2 hane ondalıktır ("12.5", "1250.50"), nokta + 3 hane binliktir ("1.250"). "1.250.50" gibi karışık giriş hata verir.
- Sonucu belirsiz gönderim: ağ hatası, ara sunucu 502/503/504 ve `code`suz 5xx (`ApiError.isOutcomeUncertain`). Kimlik `lib/pendingIds.ts` içinde bellekte, kullanıcı ve oturum bazında tutulur; aynı veriyle tekrar gönderimde aynı kimlik gider, başarıda ya da sunucunun kesin yanıtında silinir. Veresiye parmak izi sunucuyla aynıdır: hane + kuruş + normalleştirilmiş fiş no. Satış günü "Devam"da mutlak gün olarak sabitlenir.
- Onay/gerekçe pencereleri internet gidince kapanmaz ("İnternet yok, işlem yapılmadı"), yazılan gerekçe korunur.
