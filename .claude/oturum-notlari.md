# Oturum Notları

Bu dosya, her sohbetin sonunda Claude tarafından güncellenir. Amaç, bir sonraki sohbette kaldığımız yerden devam edebilmektir.
En yeni oturum en üstte yer alır.

**Format:** Tarih → Yapılanlar → Alınan kararlar → Açık konular / Sıradaki adımlar

---

## 2026-12-04 — Oturum 1: Tasarım değerlendirmesi ve yeniden başlangıç

### Yapılanlar

- CLAUDE.md okundu, proje öncesi tasarım değerlendirmesi yapıldı.
- Kullanıcı soruları `Soru-Cevap.md`'de cevapladı (dosya `.gitignore`'da, repoya girmez).
- CLAUDE.md'ye **"Tasarım Kararları"** bölümü eklendi; markdown uyarıları ve "uslü" yazım hatası düzeltildi.
- Git deposu kullanıcı tarafından başlatıldı, ilk commit yapıldı.
- Eski proje (github.com/skose241/KoopApp) incelendi. Kullanıcı, mimari eksiklikler nedeniyle o projeyi durdurdu ve bu depoda yeniden başlıyor.
- Eski projedeki ajan tanımları yeni mimariye uyarlanarak `.claude/agents/` altına eklendi: backend-agent, web-agent, mobile-agent, reviewer-agent (kod yazmaz).
- Bu oturum notları dosyası oluşturuldu ve CLAUDE.md'ye oturum notları kuralı eklendi.

- **Faz 0 (iskelet)** dal `faz-0-iskelet`, **PR #1** açıldı (birleştirme kararı kullanıcıda):
  - Backend .NET 10 modüler monolit, kendi CQRS, decorator zinciri (Loglama → Yetki → Doğrulama → Audit → Handler; yetki/audit yer tutucu), ProblemDetails + OpenAPI hata şeması, numeric(18,2) + float yasağı, build'de OpenAPI üretimi.
  - Web Vite + React + AntD + TanStack Query + Orval (hata tipi `ApiError`), Sistem Durumu sayfası.
  - Docker PostgreSQL 17 `127.0.0.1:5434` (5432 makinede başka PostgreSQL'de); CI tüm dallarda push ile çalışır.
  - Testler: backend 41/41 birim + 6/6 entegrasyon, web 10/10; CI yeşil. Reviewer iki tur: ilk turun bulguları düzeltildi, ikinci turda kritik/önemli yok.

### Alınan kararlar

- **Merkezi cari hesap defteri:** Tüm modüllerin borç/alacakları buraya; append-only, fiyat snapshot'ı, dönem kapanışı, eksi bakiye devri. Veteriner ayrı.
- **Hane:** Cari hesabın sahibi; tanımlayıcısı alışveriş uygulamasındaki **üye numarası**. Tek sorumlu kişi; değişimi TC + telefon güncellemesiyle, geçmiş korunarak.
- **Tek kooperatif;** "Multi" = çok modül. Tüm modüller tamamlanacak.
- **İzinler:** Herkes kendi hanesini görür, çalışan izinleri bunun üzerine eklenir; izinler sunucu önbelleğinden. Çalışan kendi talebini onaylayabilir (işaretlenir).
- **Uygulamayı kullanmayan haneler:** Çalışan adına işlem yapar; hane başına bildirim kanalı (Uygulama/SMS).
- **Süt:** Yalnızca kg; cihaz API'si arayüz arkasında (mock); offline-first toplama.
- **Veteriner:** Küpe no ile hayvan; TÜRKVET yayın öncesine kaldı.
- **Rezervasyon:** Su + makine ortak motor; DB seviyesinde çakışma engeli.
- **Sulama:** Eski projeden yalnızca tek seferlik üst sınır alındı; aylık sınır yok (iki sulama arası süre sınırı yeterli).
- **Ajanlar:** 4 ajan (backend, web, mobile, reviewer) yeterli; gerekirse sonra eklenecek.
- **İstek sırası:** Yetki doğrulamadan önce. **Web + API aynı alan adında** (Caddy), production'da CORS yok.
- **Kilit:** Tanınan cihaz esaslı; kilit kuralları yalnızca tanınmayan cihazlara, tanınmayan cihazdan denemede hesap sahibine uyarı.

### Açık konular / Sıradaki adımlar

- Yol haritası onaylandı (`docs/yol-haritasi.md`, Faz 0–10; mobil Faz 5; Hizmet Talep = makine, Tarım Ticaret = gübre/ilaç + depo).
- PR #1 kullanıcı birleştirince **Faz 1** (kimlik, hane, yetki) başlar; önce `docs/roller-ve-izinler.md` kullanıcıyla hazırlanır.
- `kooperatif-ornek.xlsx` (git-ignore'lu) yapay zekâyla üretilmiş; yapısı ipucu olarak kullanılır, **referans kabul edilmez** (kullanıcı). Faz 6: market ürün açıklamasının ertesi ay silinmesi kuralı, depolama şişmesine çözüm olarak düşünülmüştü; o fazda değerlendirilecek.
- Faz 1 notları: `UseForwardedHeaders` (Caddy arkasında gerçek IP), Serilog istek logunda yola TC konmaz.

**Ortam:** Docker Desktop açık olmalı. Entegrasyon testleri: `MULTIKOOP_TEST_DB="Host=localhost;Port=5434;Database=multikoop_test;Username=multikoop;Password=multikoop_dev"`. dotnet çıktısı Türkçe; İngilizce için `DOTNET_CLI_UI_LANGUAGE=en`.
- Rol/izin matrisi belgesi hazırlanmalı (eski projedeki `docs/roller-ve-izinler.md` referans alınabilir).
- Eski projedeki diğer kurallar (havuz kapasitesi/dolum süresi, bölge kısıtları, "çiftçi başvurur, çalışan yerleştirir", Admin'in mali veriye erişememesi, mali rol onayı, telefon değişikliğinde 72 saat bekleme) **ilerledikçe** değerlendirilecek (kullanıcı kararı).
