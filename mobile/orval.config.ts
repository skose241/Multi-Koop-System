import { defineConfig } from 'orval';

const input = { target: '../backend/openapi/multikoop.json' };

export default defineConfig({
  api: {
    input,
    output: {
      mode: 'tags-split',
      target: 'src/api/generated/endpoints',
      schemas: 'src/api/generated/model',
      client: 'react-query',
      httpClient: 'fetch',
      clean: true,
      headers: false,
      override: {
        fetch: { forceSuccessResponse: true },
        mutator: { path: 'src/api/client.ts', name: 'apiFetch' },
      },
    },
    hooks: { afterAllFilesWrite: 'node scripts/add-generated-header.mjs' },
  },
  zod: {
    input,
    output: {
      mode: 'tags-split',
      target: 'src/api/generated/zod',
      client: 'zod',
      fileExtension: '.zod.ts',
      clean: true,
    },
    hooks: { afterAllFilesWrite: 'node scripts/add-generated-header.mjs' },
  },
});
