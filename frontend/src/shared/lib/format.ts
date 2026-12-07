import { i18n } from '../../i18n/index.ts';
import type common from '../../i18n/locales/en/common.json';
import { hotelTimeZone } from './hotelTime.ts';

/** Money as the API sends it (decimal amount + ISO 4217 currency), in the UI language. */
export function formatMoney(amount: number, currency: string): string {
  try {
    return new Intl.NumberFormat(i18n.language, { style: 'currency', currency }).format(amount);
  } catch {
    // A malformed currency must not take the page down: show the plain amount.
    return new Intl.NumberFormat(i18n.language, { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount);
  }
}

const SAFE_ROOM_TYPE = /^[A-Za-z]{1,32}$/;

/**
 * Room type label. The contract says clients must tolerate new values, so a new plain-word type shows as sent;
 * anything else gets the generic label (T-27: no arbitrary server text, and no i18next key separators).
 */
export function roomTypeLabel(type: string): string {
  if (!SAFE_ROOM_TYPE.test(type)) return i18n.t('roomTypes.other', { ns: 'common' });
  return i18n.exists(`roomTypes.${type}`, { ns: 'common' })
    ? i18n.t(`roomTypes.${type as keyof typeof common.roomTypes}`, { ns: 'common' })
    : type;
}

/** A hotel calendar date (`YYYY-MM-DD`) for display; formatted in UTC so no zone can shift the day. */
export function formatStayDate(date: string): string {
  const [y, m, d] = date.split('-').map(Number);
  if (!y || !m || !d) return date;
  // A malformed or out-of-range value from the server must not take the page down: show it as sent.
  try {
    return new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeZone: 'UTC' }).format(
      new Date(Date.UTC(y, m - 1, d)),
    );
  } catch {
    return date;
  }
}

/** A UTC instant from the API (`createdAt`), shown in the hotel's time zone (D-09). */
export function formatInstant(instant: string, timeZone: string = hotelTimeZone()): string {
  const value = new Date(instant);
  if (Number.isNaN(value.getTime())) return '';
  try {
    return new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short', timeZone }).format(value);
  } catch {
    return '';
  }
}
