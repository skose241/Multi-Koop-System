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
- **Kilit:** Tanınan cihaz esaslı; kilit kuralları yalnızca tanınmayan cihazlara, tanınmayan cihazdan denemede hesap sahibine uyarı.

### Açık konular / Sıradaki adımlar

- Yol haritası taslağı `docs/yol-haritasi.md`'de (Faz 0–10). Kullanıcı onayı bekleniyor: mobilin Faz 5'te başlaması ve "Hizmet Talep = makine", "Tarım Ticaret = gübre/ilaç + depo" eşleştirmesi. Onaydan sonra Faz 0 (iskelet) başlar.
- Rol/izin matrisi belgesi hazırlanmalı (eski projedeki `docs/roller-ve-izinler.md` referans alınabilir).
- Eski projedeki diğer kurallar (havuz kapasitesi/dolum süresi, bölge kısıtları, "çiftçi başvurur, çalışan yerleştirir", Admin'in mali veriye erişememesi, mali rol onayı, telefon değişikliğinde 72 saat bekleme) **ilerledikçe** değerlendirilecek (kullanıcı kararı).
