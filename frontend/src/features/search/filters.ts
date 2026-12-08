import { RoomType } from '../../api/generated/model/roomType.ts';
import type { SearchAvailabilityParams } from '../../api/generated/model/searchAvailabilityParams.ts';

/** F-61 filters as the URL keeps them (`?roomType=Suite&roomType=Deluxe&minPrice=90&maxPrice=150`). */
export interface RoomFilters {
  readonly roomTypes: readonly RoomType[];
  /** Plain decimal text (`''` = no bound), so the inputs show exactly what was typed. */
  readonly minPrice: string;
  readonly maxPrice: string;
}

export const ROOM_TYPES: readonly RoomType[] = Object.values(RoomType);
export const MAX_PRICE = 100_000;
export const NO_FILTERS: RoomFilters = { roomTypes: [], minPrice: '', maxPrice: '' };

const PRICE = /^\d{1,6}(\.\d{1,2})?$/;

export type PriceProblem = 'invalidPrice' | 'priceTooHigh' | 'maxBelowMin';

/** Field problems of a price pair, as i18n keys under `search:filters.validation`. */
export function priceProblems(
  minPrice: string,
  maxPrice: string,
): Partial<Record<'minPrice' | 'maxPrice', PriceProblem>> {
  const problems: Partial<Record<'minPrice' | 'maxPrice', PriceProblem>> = {};
  for (const [field, value] of [
    ['minPrice', minPrice],
    ['maxPrice', maxPrice],
  ] as const) {
    if (value === '') continue;
    if (!PRICE.test(value)) problems[field] = 'invalidPrice';
    else if (Number(value) > MAX_PRICE) problems[field] = 'priceTooHigh';
  }
  if (
    !problems.minPrice &&
    !problems.maxPrice &&
    minPrice !== '' &&
    maxPrice !== '' &&
    Number(maxPrice) < Number(minPrice)
  ) {
    problems.maxPrice = 'maxBelowMin';
  }
  return problems;
}

/**
 * Filters from the URL. A hand-edited or old link never reaches the API as a 400: unknown room types are dropped,
 * and an invalid price pair is ignored.
 */
export function filtersFromParams(params: URLSearchParams): RoomFilters {
  const roomTypes = ROOM_TYPES.filter((type) => params.getAll('roomType').includes(type));
  const minPrice = params.get('minPrice')?.trim() ?? '';
  const maxPrice = params.get('maxPrice')?.trim() ?? '';
  const valid = Object.keys(priceProblems(minPrice, maxPrice)).length === 0;
  return { roomTypes, minPrice: valid ? minPrice : '', maxPrice: valid ? maxPrice : '' };
}

/** Writes the filters into URL parameters (the stay parameters stay as they are). */
export function withFilters(params: URLSearchParams, filters: RoomFilters): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete('roomType');
  next.delete('minPrice');
  next.delete('maxPrice');
  for (const type of filters.roomTypes) next.append('roomType', type);
  if (filters.minPrice !== '') next.set('minPrice', filters.minPrice);
  if (filters.maxPrice !== '') next.set('maxPrice', filters.maxPrice);
  return next;
}

export function hasFilters(filters: RoomFilters): boolean {
  return filters.roomTypes.length > 0 || filters.minPrice !== '' || filters.maxPrice !== '';
}

/** The API's query parameters for the filters (absent when not set). */
export function filterParams(
  filters: RoomFilters,
): Pick<SearchAvailabilityParams, 'roomType' | 'minPrice' | 'maxPrice'> {
  return {
    ...(filters.roomTypes.length > 0 ? { roomType: [...filters.roomTypes] } : {}),
    ...(filters.minPrice !== '' ? { minPrice: Number(filters.minPrice) } : {}),
    ...(filters.maxPrice !== '' ? { maxPrice: Number(filters.maxPrice) } : {}),
  };
}

/** A stable part of the query key: the same filters always give the same string. */
export function filterKey(filters: RoomFilters): string {
  return hasFilters(filters) ? `${filters.roomTypes.join(',')}|${filters.minPrice}|${filters.maxPrice}` : '';
}
