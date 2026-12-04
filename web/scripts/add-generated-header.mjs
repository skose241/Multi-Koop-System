// Orval çıktısının her dosyasının başına "elle düzenlenmez" notu ekler.
import { readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const root = new URL('../src/api/generated', import.meta.url).pathname.replace(
  /^\/([A-Za-z]:)/,
  '$1',
);
const marker = 'ELLE DÜZENLENMEZ';
const header = `// Bu dosya Orval tarafından üretilir; ${marker}. Değişiklik için backend OpenAPI'sini güncelleyip \`npm run generate:api\` çalıştırın.\n/* eslint-disable */\n`;

function walk(dir) {
  for (const name of readdirSync(dir)) {
    const p = join(dir, name);
    if (statSync(p).isDirectory()) walk(p);
    else if (p.endsWith('.ts')) {
      const text = readFileSync(p, 'utf8');
      if (!text.includes(marker)) writeFileSync(p, header + text);
    }
  }
}
walk(decodeURIComponent(root));
