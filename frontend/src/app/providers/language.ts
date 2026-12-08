import { useSyncExternalStore } from 'react';
import { currentLanguage, i18n, setLanguage, type Language } from '../../i18n/index.ts';
import { loadAntdLocale } from './antdLocale.ts';

/**
 * Switches the whole UI: AntD's locale chunk is loaded first, so the app's strings, AntD's texts and the
 * direction all change in the same render (frontend.md section 8, F-60).
 */
export async function changeLanguage(language: string, options?: { remember?: boolean }): Promise<Language> {
  const target = language === 'he' ? 'he' : 'en';
  await loadAntdLocale(target);
  return setLanguage(target, options);
}

function subscribe(onChange: () => void): () => void {
  i18n.on('languageChanged', onChange);
  return () => {
    i18n.off('languageChanged', onChange);
  };
}

/** The active language, re-rendering on every switch. */
export function useLanguage(): Language {
  return useSyncExternalStore(subscribe, currentLanguage, currentLanguage);
}
