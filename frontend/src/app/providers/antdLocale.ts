import type { Locale } from 'antd/es/locale';
import enUS from 'antd/locale/en_US';
import type { Language } from '../../i18n/index.ts';

const loaded = new Map<Language, Locale>([['en', enUS]]);

/** AntD's built-in texts for a language; Hebrew is a lazy chunk, English is bundled (frontend.md section 8). */
export async function loadAntdLocale(language: Language): Promise<Locale> {
  const cached = loaded.get(language);
  if (cached) return cached;
  const { default: locale } = await import('antd/locale/he_IL');
  loaded.set(language, locale);
  return locale;
}

/** The AntD locale if it is loaded already, else English (the strings of the app switch first). */
export function antdLocale(language: Language): Locale {
  return loaded.get(language) ?? enUS;
}
