import { addDays, isIsoDate, nightsBetween } from '../../shared/lib/hotelTime.ts';

/** A closed range of hotel days (both ends included), as analytics-api takes it. */
export interface DayRange {
  readonly from: string;
  readonly to: string;
}

/** analytics-api's limit (docs/api/analytics-api.yaml): at most 366 days in one request. */
export const MAX_RANGE_DAYS = 366;

export type RangePreset = 'past30' | 'next30' | 'next90';

export const PRESETS: readonly RangePreset[] = ['past30', 'next30', 'next90'];

/** The preset's range around `today` (a hotel date). */
export function presetRange(preset: RangePreset, today: string): DayRange {
  switch (preset) {
    case 'past30':
      return { from: addDays(today, -29), to: today };
    case 'next30':
      return { from: today, to: addDays(today, 29) };
    case 'next90':
      return { from: today, to: addDays(today, 89) };
  }
}

/** The default view: the last two weeks and the next two, so both the trend and upcoming occupancy show. */
export function defaultRange(today: string): DayRange {
  return { from: addDays(today, -14), to: addDays(today, 14) };
}

export type RangeProblem = 'invalidDate' | 'toBeforeFrom' | 'tooLong';

/** Why a range cannot be sent, or null when it can. */
export function rangeProblem(range: DayRange): RangeProblem | null {
  if (!isIsoDate(range.from) || !isIsoDate(range.to)) return 'invalidDate';
  const days = nightsBetween(range.from, range.to) + 1;
  if (days < 1) return 'toBeforeFrom';
  if (days > MAX_RANGE_DAYS) return 'tooLong';
  return null;
}

/** The range from the URL (`?from&to`), or the default when either is missing or the pair is unusable. */
export function rangeFromSearch(params: URLSearchParams, today: string): DayRange {
  const range = { from: params.get('from') ?? '', to: params.get('to') ?? '' };
  return rangeProblem(range) === null ? range : defaultRange(today);
}
