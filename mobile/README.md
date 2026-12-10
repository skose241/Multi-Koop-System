# Multi-Koop Mobil

Çiftçi ve çalışan uygulaması (Expo SDK 58, React Native, React Navigation, React Native Paper).
Bu aşamada: giriş (TC + PIN), ilk giriş / PIN'imi unuttum (SMS kodu), ana sayfa, ayarlar (PIN değiştir, çıkış).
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
giriş, OTP akışı ve geri tuşu, çıkış, PIN değiştirme, PIN doğrulaması, önbellek ayrımı.
