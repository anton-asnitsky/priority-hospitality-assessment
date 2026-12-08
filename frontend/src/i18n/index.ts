import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import analytics from './locales/en/analytics.json';
import auth from './locales/en/auth.json';
import booking from './locales/en/booking.json';
import common from './locales/en/common.json';
import errors from './locales/en/errors.json';
import guest from './locales/en/guest.json';
import loyalty from './locales/en/loyalty.json';
import preferences from './locales/en/preferences.json';
import search from './locales/en/search.json';

/** English is bundled; other languages are lazy-loaded with their AntD locale (frontend.md section 8, F-60). */
export const resources = {
  en: { common, auth, errors, search, booking, guest, analytics, preferences, loyalty },
} as const;

export const LANGUAGES = ['en', 'he'] as const;
export type Language = (typeof LANGUAGES)[number];

/** The user's choice only: a language code, nothing sensitive (frontend.md section 8). */
export const LANGUAGE_STORAGE_KEY = 'grand-hotel.language';

const NAMESPACES = [
  'common',
  'auth',
  'errors',
  'search',
  'booking',
  'guest',
  'analytics',
  'preferences',
  'loyalty',
] as const;

void i18n.use(initReactI18next).init({
  lng: 'en',
  fallbackLng: 'en',
  supportedLngs: [...LANGUAGES],
  ns: [...NAMESPACES],
  defaultNS: 'common',
  resources,
  interpolation: { escapeValue: false },
  returnNull: false,
});

export function isLanguage(value: unknown): value is Language {
  return typeof value === 'string' && (LANGUAGES as readonly string[]).includes(value);
}

/** The active UI language, always one of {@link LANGUAGES}. */
export function currentLanguage(): Language {
  return isLanguage(i18n.language) ? i18n.language : 'en';
}

function readStoredLanguage(): Language | undefined {
  try {
    const stored = window.localStorage.getItem(LANGUAGE_STORAGE_KEY);
    return isLanguage(stored) ? stored : undefined;
  } catch {
    return undefined;
  }
}

/** First visit: the stored choice, else Hebrew for a Hebrew browser, else English. */
export function initialLanguage(): Language {
  const stored = readStoredLanguage();
  if (stored) return stored;
  const preferred = typeof navigator === 'undefined' ? [] : [...navigator.languages, navigator.language];
  return preferred.some((tag) => /^(he|iw)\b/i.test(tag)) ? 'he' : 'en';
}

async function loadResources(language: Language): Promise<void> {
  if (language === 'en' || i18n.hasResourceBundle(language, 'common')) return;
  const { default: bundle } = await import('./locales/he/index.ts');
  for (const ns of NAMESPACES) i18n.addResourceBundle(language, ns, bundle[ns], true, true);
}

/** Sets `<html lang dir>` so the browser, assistive technology and AntD agree on the direction. */
function applyToDocument(language: Language): void {
  const root = document.documentElement;
  root.lang = language;
  root.dir = i18n.dir(language);
}

/**
 * Switches the UI language: loads its strings (and, through the `languageChanged` listeners, its AntD locale),
 * updates `<html lang dir>` and remembers the choice. Unknown values fall back to English.
 */
export async function setLanguage(language: string, { remember = true } = {}): Promise<Language> {
  const target: Language = isLanguage(language) ? language : 'en';
  await loadResources(target);
  await i18n.changeLanguage(target);
  applyToDocument(target);
  if (remember) {
    try {
      window.localStorage.setItem(LANGUAGE_STORAGE_KEY, target);
    } catch {
      // Private mode or storage disabled: the choice lasts for this page only.
    }
  }
  return target;
}

export { i18n };
