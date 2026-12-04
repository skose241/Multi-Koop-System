# Multi-Koop Web Paneli

Vite + React + TypeScript (strict) + Ant Design (tr_TR) + React Router + TanStack Query.

## Kurulum

```
npm install
```

Node 22+ önerilir (Node 26 ile geliştirildi).

## Çalıştırma

```
npm run dev      # http://localhost:5173
```

API adresi `VITE_API_BASE_URL` ile verilir; geliştirmede varsayılan `http://localhost:5080`.
`.env.local` ile geçersiz kılınabilir (`.env.example`'a bakın). **Production build'de değişken zorunludur**, yoksa build hata verir:

```
VITE_API_BASE_URL=https://api.ornek.com npm run build
```

## API kodu üretimi (Orval)

Backend build'i `backend/openapi/multikoop.json` dosyasını üretir. Sonra:

```
npm run generate:api
```

Çıktı `src/api/generated/` altındadır (`endpoints/`, `model/`, `zod/`); **elle düzenlenmez**, ESLint ve Prettier'dan hariçtir ve üretilen çıktı depoya eklenir (CI güncellik kontrolü için). İstekler `src/api/client.ts` içindeki `apiFetch` mutator'ından geçer; hata yanıtları (ProblemDetails) `ApiError`'a dönüştürülür. JWT başlığı eklenecek yer `buildAuthHeaders`'tır.

## Kalite komutları

```
npm run typecheck
npm run lint
npm test          # Vitest + Testing Library + MSW, tek çalıştırma
npm run build
```

## Yapı

- `src/layout/menuConfig.tsx`: yan menünün tek kaynağı (ileride `permission` ile süzülecek)
- `src/router.tsx`: lazy yüklenen route'lar
- `src/features/`: özellik bazlı bileşenler
