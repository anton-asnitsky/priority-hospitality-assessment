import { describe, expect, it } from 'vitest';
import { defaultRange, presetRange, rangeFromSearch, rangeProblem } from './range.ts';

const today = '2027-03-15';

describe('analytics date range', () => {
  it('defaults to two weeks back and two weeks ahead of the hotel day', () => {
    expect(defaultRange(today)).toEqual({ from: '2027-03-01', to: '2027-03-29' });
  });

  it.each([
    ['past30', { from: '2027-02-14', to: '2027-03-15' }],
    ['next30', { from: '2027-03-15', to: '2027-04-13' }],
    ['next90', { from: '2027-03-15', to: '2027-06-12' }],
  ] as const)('preset %s', (preset, range) => {
    expect(presetRange(preset, today)).toEqual(range);
  });

  it.each([
    [{ from: '2027-03-01', to: '2027-03-01' }, null],
    [{ from: '2027-01-01', to: '2027-12-31' }, null],
    [{ from: '2028-01-01', to: '2028-12-31' }, null],
    [{ from: '2027-01-01', to: '2028-01-02' }, 'tooLong'],
    [{ from: '2027-03-02', to: '2027-03-01' }, 'toBeforeFrom'],
    [{ from: '2027-02-30', to: '2027-03-01' }, 'invalidDate'],
    [{ from: '', to: '2027-03-01' }, 'invalidDate'],
  ])('%o is %s', (range, problem) => {
    expect(rangeProblem(range)).toBe(problem);
  });

  it('reads a valid range from the URL and falls back to the default otherwise', () => {
    expect(rangeFromSearch(new URLSearchParams('from=2027-01-01&to=2027-01-31'), today)).toEqual({
      from: '2027-01-01',
      to: '2027-01-31',
    });
    expect(rangeFromSearch(new URLSearchParams('from=2027-01-31&to=2027-01-01'), today)).toEqual(defaultRange(today));
    expect(rangeFromSearch(new URLSearchParams('from=<script>'), today)).toEqual(defaultRange(today));
  });
});
