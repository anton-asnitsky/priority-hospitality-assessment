import { describe, expect, it } from 'vitest';
import { filterKey, filterParams, filtersFromParams, NO_FILTERS, priceProblems, withFilters } from './filters.ts';

describe('search filters (F-61)', () => {
  it('reads known room types and a valid price pair from the URL, in a fixed order', () => {
    const filters = filtersFromParams(
      new URLSearchParams('roomType=Suite&roomType=Penthouse&roomType=Standard&minPrice=90&maxPrice=150.5'),
    );

    expect(filters).toEqual({ roomTypes: ['Standard', 'Suite'], minPrice: '90', maxPrice: '150.5' });
    expect(filterParams(filters)).toEqual({ roomType: ['Standard', 'Suite'], minPrice: 90, maxPrice: 150.5 });
    expect(filterKey(filters)).toBe('Standard,Suite|90|150.5');
  });

  it('ignores a price pair the API would reject, so an edited link never becomes a 400', () => {
    for (const query of [
      'minPrice=-5',
      'minPrice=1e3',
      'maxPrice=100001',
      'minPrice=150&maxPrice=90',
      'minPrice=9.999',
    ]) {
      const filters = filtersFromParams(new URLSearchParams(query));
      expect(filters, query).toEqual(NO_FILTERS);
      expect(filterParams(filters), query).toEqual({});
    }
  });

  it('names the problem of each price field', () => {
    expect(priceProblems('', '')).toEqual({});
    expect(priceProblems('abc', '')).toEqual({ minPrice: 'invalidPrice' });
    expect(priceProblems('', '200000')).toEqual({ maxPrice: 'priceTooHigh' });
    expect(priceProblems('150', '90')).toEqual({ maxPrice: 'maxBelowMin' });
    expect(priceProblems('90', '90')).toEqual({});
  });

  it('writes filters next to the stay and removes cleared ones', () => {
    const stay = new URLSearchParams('checkin=2027-01-10&checkout=2027-01-12&roomType=Deluxe&minPrice=1');

    expect(withFilters(stay, { roomTypes: ['Suite'], minPrice: '', maxPrice: '200' }).toString()).toBe(
      'checkin=2027-01-10&checkout=2027-01-12&roomType=Suite&maxPrice=200',
    );
    expect(withFilters(stay, NO_FILTERS).toString()).toBe('checkin=2027-01-10&checkout=2027-01-12');
    expect(filterKey(NO_FILTERS)).toBe('');
  });
});
