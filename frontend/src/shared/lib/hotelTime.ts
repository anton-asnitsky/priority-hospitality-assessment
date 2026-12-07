/**
 * Hotel calendar dates (D-09): "today" is the current date in the **hotel's** time zone, never the browser's, so the
 * SPA and the API (`checkin_in_past`) agree. Dates are `YYYY-MM-DD` strings; arithmetic runs in UTC so the browser's
 * own zone and its daylight-saving changes cannot shift a day.
 */
export const DEFAULT_HOTEL_TIME_ZONE = 'Asia/Jerusalem';

const ISO_DATE = /^(\d{4})-(\d{2})-(\d{2})$/;
const DAY_MS = 86_400_000;

function isTimeZone(value: string): boolean {
  try {
    new Intl.DateTimeFormat('en', { timeZone: value });
    return true;
  } catch {
    return false;
  }
}

/**
 * The hotel's IANA time zone: the `<meta name="hotel-time-zone">` the frontend container renders from
 * `HOTEL_TIME_ZONE` (the value booking-api reads as `Hotel__TimeZone`), else `VITE_HOTEL_TIME_ZONE`, else the default.
 */
export function hotelTimeZone(): string {
  const candidates = [
    document.querySelector<HTMLMetaElement>('meta[name="hotel-time-zone"]')?.content.trim(),
    (import.meta.env.VITE_HOTEL_TIME_ZONE as string | undefined)?.trim(),
  ];
  return candidates.find((zone): zone is string => Boolean(zone) && isTimeZone(zone ?? '')) ?? DEFAULT_HOTEL_TIME_ZONE;
}

/** Today's date in the hotel's time zone, as `YYYY-MM-DD`. */
export function hotelToday(now: Date = new Date(), timeZone: string = hotelTimeZone()): string {
  // en-CA formats as YYYY-MM-DD.
  return new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(now);
}

function toUtc(date: string): number | null {
  const match = ISO_DATE.exec(date);
  if (!match) return null;
  const [, y, m, d] = match.map(Number) as [number, number, number, number];
  const time = Date.UTC(y, m - 1, d);
  const parsed = new Date(time);
  // Rejects dates that do not exist, such as 2027-02-30.
  return parsed.getUTCFullYear() === y && parsed.getUTCMonth() === m - 1 && parsed.getUTCDate() === d ? time : null;
}

function fromUtc(time: number): string {
  return new Date(time).toISOString().slice(0, 10);
}

/** A real calendar date in `YYYY-MM-DD` form. */
export function isIsoDate(value: string): boolean {
  return toUtc(value) !== null;
}

export function addDays(date: string, days: number): string {
  const time = toUtc(date);
  if (time === null) throw new RangeError(`Not a date: ${date}`);
  return fromUtc(time + days * DAY_MS);
}

/** Like .NET `DateOnly.AddMonths` (the API's horizon rule): the day is clamped to the end of a shorter month. */
export function addMonths(date: string, months: number): string {
  const time = toUtc(date);
  if (time === null) throw new RangeError(`Not a date: ${date}`);
  const start = new Date(time);
  const target = new Date(Date.UTC(start.getUTCFullYear(), start.getUTCMonth() + months, 1));
  const lastDay = new Date(Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0)).getUTCDate();
  target.setUTCDate(Math.min(start.getUTCDate(), lastDay));
  return fromUtc(target.getTime());
}

/** Nights between two dates (`to - from` in days). */
export function nightsBetween(from: string, to: string): number {
  const a = toUtc(from);
  const b = toUtc(to);
  if (a === null || b === null) throw new RangeError(`Not a date: ${from} / ${to}`);
  return Math.round((b - a) / DAY_MS);
}
