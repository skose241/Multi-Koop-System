import react from '@vitejs/plugin-react';
import { defineConfig, loadEnv } from 'vite';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  // Production build'de değişken bilerek zorunlu (boş değer = aynı alan adı, göreli /api): yanlış ortama bağlanan paket üretilmesin.
  if (mode === 'production' && !('VITE_API_BASE_URL' in env)) {
    throw new Error(
      'VITE_API_BASE_URL tanımlı değil. Production build için tanımlanmalı (aynı alan adı için boş bırakın).',
    );
  }
  return {
    plugins: [react()],
    build: {
      rolldownOptions: {
        output: {
          // Ana paketi bölerek önbelleğe alınabilir parçalar üretir (sayfalar zaten route bazlı lazy yüklenir).
          codeSplitting: {
            groups: [
              {
                name: 'react-vendor',
                test: (id: string) =>
                  /node_modules.(react|react-dom|react-router|react-router-dom|scheduler).[^.]/.test(
                    id,
                  ),
                priority: 30,
              },
              {
                name: 'query-vendor',
                test: (id: string) => id.includes('@tanstack'),
                priority: 20,
              },
            ],
          },
        },
      },
    },
    server: {
      port: 5173,
      strictPort: true,
      // Panel ve API aynı kaynaktan sunulur (CORS yok); geliştirmede /api yerel API'ye iletilir.
      proxy: { '/api': { target: env.VITE_DEV_API_TARGET || 'http://localhost:5080' } },
    },
    test: {
      globals: true,
      environment: 'jsdom',
      setupFiles: ['./src/test/setup.ts'],
      testTimeout: 20000,
      hookTimeout: 20000,
      css: false,
    },
  };
});
