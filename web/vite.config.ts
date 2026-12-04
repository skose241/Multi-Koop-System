import react from '@vitejs/plugin-react';
import { defineConfig, loadEnv } from 'vite';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  // Production build'de API adresi bilerek zorunlu: yanlış ortama bağlanan paket üretilmesin.
  if (mode === 'production' && !env.VITE_API_BASE_URL) {
    throw new Error(
      'VITE_API_BASE_URL tanımlı değil. Production build için API taban adresi zorunludur.',
    );
  }
  return {
    plugins: [react()],
    server: { port: 5173, strictPort: true },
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
