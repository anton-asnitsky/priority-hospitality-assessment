import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';

// Bundle budget (ADR 0009 rule 7, frontend.md section 10): what a first visit to /search downloads -
// the entry chunk, its static imports and the lazy /search route chunk - must stay inside the budget.
const JS_BUDGET_KB = 260;
const CSS_BUDGET_KB = 50;

interface Chunk {
  file: string;
  imports?: string[];
  css?: string[];
  isEntry?: boolean;
}

const root = dirname(dirname(fileURLToPath(import.meta.url)));
const dist = resolve(root, 'dist');
const manifest = JSON.parse(readFileSync(resolve(dist, '.vite/manifest.json'), 'utf8')) as Record<string, Chunk>;

const files = new Set<string>();
function collect(key: string): void {
  const chunk = manifest[key];
  if (!chunk || files.has(chunk.file)) return;
  files.add(chunk.file);
  for (const css of chunk.css ?? []) files.add(css);
  for (const imported of chunk.imports ?? []) collect(imported);
}

collect('index.html');
collect('src/features/search/SearchPage.tsx');

const gzipKb = (file: string) => gzipSync(readFileSync(resolve(dist, file))).length / 1024;
const js = [...files].filter((file) => file.endsWith('.js')).reduce((sum, file) => sum + gzipKb(file), 0);
const css = [...files].filter((file) => file.endsWith('.css')).reduce((sum, file) => sum + gzipKb(file), 0);

console.log(`/search initial JS: ${js.toFixed(1)} kB gzip (budget ${String(JS_BUDGET_KB)} kB)`);
console.log(`/search initial CSS: ${css.toFixed(1)} kB gzip (budget ${String(CSS_BUDGET_KB)} kB)`);
if (js > JS_BUDGET_KB || css > CSS_BUDGET_KB) {
  console.error('Bundle budget exceeded: trim imports or lazy-load (ADR 0009 rule 7).');
  process.exit(1);
}
