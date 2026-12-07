import * as z from 'zod/mini';
import { i18n } from '../../i18n/index.ts';
import type common from '../../i18n/locales/en/common.json';
import { addMonths, isIsoDate, nightsBetween } from '../lib/hotelTime.ts';

/** The API's stay-date rules (StayDatesValidator, OpenAPI `checkin` / `checkout`), mirrored for instant feedback. */
export const MAX_NIGHTS = 30;
export const MAX_MONTHS_AHEAD = 18;

export interface StayDates {
  readonly checkIn: string;
  readonly checkOut: string;
}

/** Latest allowed check-in for a given hotel "today" (the API's `checkin_too_far` horizon). */
export function lastCheckIn(today: string): string {
  return addMonths(today, MAX_MONTHS_AHEAD);
}

type ValidationKey = keyof typeof common.stayDates.validation;

function message(key: ValidationKey, options: Record<string, number> = {}): string {
  return i18n.t(`stayDates.validation.${key}`, { ns: 'common', ...options });
}

/** The first broken rule per field, as UI copy; empty when the stay is valid. */
export function stayDateErrors(
  today: string,
  { checkIn, checkOut }: StayDates,
): Partial<Record<keyof StayDates, string>> {
  const errors: Partial<Record<keyof StayDates, string>> = {};
  const checkInValid = isIsoDate(checkIn);
  if (checkIn === '') errors.checkIn = message('checkInRequired');
  else if (!checkInValid) errors.checkIn = message('invalidDate');
  else if (checkIn < today) errors.checkIn = message('checkInInPast');
  else if (checkIn > lastCheckIn(today)) errors.checkIn = message('checkInTooFar', { months: MAX_MONTHS_AHEAD });

  if (checkOut === '') errors.checkOut = message('checkOutRequired');
  else if (!isIsoDate(checkOut)) errors.checkOut = message('invalidDate');
  else if (checkInValid && checkOut <= checkIn) errors.checkOut = message('checkOutAfterCheckIn');
  else if (checkInValid && nightsBetween(checkIn, checkOut) > MAX_NIGHTS)
    errors.checkOut = message('maxStay', { nights: MAX_NIGHTS });
  return errors;
}

/**
 * Zod schema for a stay (search and, from F-22, edit dates). `today` is the hotel's today (D-09), passed in so the
 * rules stay pure and testable. Messages come from `common:stayDates.validation` (UX validation copy) in the
 * current language, so build the schema again when the language changes. `zod/mini` keeps the rules out of the
 * /search budget's way (about 5 kB gzip instead of about 20 kB for classic Zod).
 */
export function stayDatesSchema(today: string) {
  return z.object({ checkIn: z.string().check(z.trim()), checkOut: z.string().check(z.trim()) }).check(
    z.superRefine((stay, ctx) => {
      for (const [field, text] of Object.entries(stayDateErrors(today, stay))) {
        ctx.addIssue({ code: 'custom', path: [field], message: text, input: stay });
      }
    }),
  );
}
