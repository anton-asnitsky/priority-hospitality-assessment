import { readFileSync, readdirSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterEach, describe, expect, it, vi } from 'vitest';
import he from './locales/he/index.ts';
import { LANGUAGE_STORAGE_KEY, i18n, initialLanguage, resources, setLanguage } from './index.ts';

type Tree = Record<string, unknown>;

function flatten(tree: Tree, prefix = ''): Map<string, string> {
  const out = new Map<string, string>();
  for (const [key, value] of Object.entries(tree)) {
    const path = prefix ? `${prefix}.${key}` : key;
    if (typeof value === 'string') out.set(path, value);
    else for (const [k, v] of flatten(value as Tree, path)) out.set(k, v);
  }
  return out;
}

const PLURAL = /_(zero|one|two|few|many|other)$/;
const placeholders = (text: string) => [...text.matchAll(/\{\{(\w+)\}\}/g)].map((m) => m[1]).sort();

describe('Hebrew resources', () => {
  for (const ns of Object.keys(resources.en) as (keyof typeof resources.en)[]) {
    const en = flatten(resources.en[ns]);
    const hebrew = flatten(he[ns]);

    it(`${ns}: every English key has a Hebrew translation, with no extra keys`, () => {
      const base = (key: string) => key.replace(PLURAL, '');
      expect([...new Set([...hebrew.keys()].map(base))].sort()).toEqual([...new Set([...en.keys()].map(base))].sort());
      for (const key of en.keys()) {
        if (PLURAL.test(key)) {
          // Hebrew needs one, two and other (Intl.PluralRules('he')).
          for (const form of ['one', 'two', 'other'])
            expect(hebrew.has(key.replace(PLURAL, `_${form}`)), key).toBe(true);
        }
      }
    });

    it(`${ns}: no empty strings, and the same placeholders as English`, () => {
      for (const [key, text] of hebrew) {
        expect(text.trim(), key).not.toBe('');
        // escapeValue is off because React escapes (T-27): translations must never carry markup.
        expect(text, key).not.toMatch(/[<>]/);
        // Hebrew may spell out one and two ("לילה אחד") instead of {{count}}; every other placeholder must survive.
        const english = en.get(key) ?? en.get(key.replace(PLURAL, '_other')) ?? '';
        const expected = placeholders(english).filter((p) => !(p === 'count' && /_(one|two)$/.test(key)));
        expect(
          placeholders(text).filter((p) => !(p === 'count' && /_(one|two)$/.test(key))),
          key,
        ).toEqual(expected);
      }
    });
  }
});

describe('language selection', () => {
  afterEach(async () => {
    vi.unstubAllGlobals();
    window.localStorage.clear();
    await setLanguage('en', { remember: false });
  });

  it('uses the stored choice first', () => {
    window.localStorage.setItem(LANGUAGE_STORAGE_KEY, 'he');
    expect(initialLanguage()).toBe('he');
  });

  it('ignores an unknown stored value and falls back to the browser language', () => {
    window.localStorage.setItem(LANGUAGE_STORAGE_KEY, '<script>');
    vi.stubGlobal('navigator', { languages: ['he-IL', 'en'], language: 'he-IL' });
    expect(initialLanguage()).toBe('he');
  });

  it('defaults to English for other browsers', () => {
    vi.stubGlobal('navigator', { languages: ['fr-FR'], language: 'fr-FR' });
    expect(initialLanguage()).toBe('en');
  });

  it('switches to Hebrew right to left, remembers it, and back', async () => {
    await setLanguage('he');

    expect(i18n.t('nav.search')).toBe('חיפוש חדר');
    expect(i18n.t('details.nights', { ns: 'booking', count: 2 })).toBe('שני לילות');
    expect(i18n.t('details.nights', { ns: 'booking', count: 5 })).toBe('5 לילות');
    expect(document.documentElement).toHaveAttribute('dir', 'rtl');
    expect(document.documentElement).toHaveAttribute('lang', 'he');
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe('he');

    await setLanguage('xx');

    expect(i18n.language).toBe('en');
    expect(document.documentElement).toHaveAttribute('dir', 'ltr');
  });
});

describe('styles', () => {
  const src = resolve(dirname(fileURLToPath(import.meta.url)), '..');
  const cssFiles = (dir: string): string[] =>
    readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
      const path = join(dir, entry.name);
      if (entry.isDirectory()) return entry.name === 'generated' ? [] : cssFiles(path);
      return entry.name.endsWith('.css') ? [path] : [];
    });

  it('use logical properties only, so right to left needs no CSS of its own (frontend.md section 8)', () => {
    const physicalProperty =
      /(^|[\s;{])((margin|padding|border)-(left|right)|left|right|(min-|max-)?(width|height))\s*:/m;
    const physicalValue = /(text-align|float|clear)\s*:\s*(left|right)\b/;
    expect(physicalProperty.test('a { margin-left: 1px }') && physicalValue.test('a{text-align: right}')).toBe(true);
    const offenders = cssFiles(src).filter((file) => {
      const css = readFileSync(file, 'utf8');
      return physicalProperty.test(css) || physicalValue.test(css);
    });
    expect(cssFiles(src).length).toBeGreaterThan(3);
    expect(offenders).toEqual([]);
  });
});
