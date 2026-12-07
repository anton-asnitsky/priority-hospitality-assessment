import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import auth from './locales/en/auth.json';
import common from './locales/en/common.json';
import errors from './locales/en/errors.json';

/** Every string goes through `t()` from M2 (English only); F-60 adds `he` and RTL without touching pages. */
export const resources = { en: { common, auth, errors } } as const;

void i18n.use(initReactI18next).init({
  lng: 'en',
  fallbackLng: 'en',
  ns: ['common', 'auth', 'errors'],
  defaultNS: 'common',
  resources,
  interpolation: { escapeValue: false },
  returnNull: false,
});

export { i18n };
