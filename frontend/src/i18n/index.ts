import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import auth from './locales/en/auth.json';
import booking from './locales/en/booking.json';
import common from './locales/en/common.json';
import errors from './locales/en/errors.json';
import guest from './locales/en/guest.json';
import search from './locales/en/search.json';

/** Every string goes through `t()` from M2 (English only); F-60 adds `he` and RTL without touching pages. */
export const resources = { en: { common, auth, errors, search, booking, guest } } as const;

void i18n.use(initReactI18next).init({
  lng: 'en',
  fallbackLng: 'en',
  ns: ['common', 'auth', 'errors', 'search', 'booking', 'guest'],
  defaultNS: 'common',
  resources,
  interpolation: { escapeValue: false },
  returnNull: false,
});

export { i18n };
