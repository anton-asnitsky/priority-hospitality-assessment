import { i18n } from '../../i18n/index.ts';
import type common from '../../i18n/locales/en/common.json';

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
