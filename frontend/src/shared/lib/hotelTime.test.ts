import { afterEach, describe, expect, it } from 'vitest';
import { addDays, addMonths, hotelTimeZone, hotelToday, isIsoDate, nightsBetween } from './hotelTime.ts';

describe('hotelToday', () => {
  it('uses the hotel time zone, not the browser zone', () => {
    // 22:30 UTC on 9 Jan is already 10 Jan in Jerusalem (UTC+2).
    const instant = new Date('2027-01-09T22:30:00Z');
    expect(hotelToday(instant, 'Asia/Jerusalem')).toBe('2027-01-10');
    expect(hotelToday(instant, 'America/New_York')).toBe('2027-01-09');
  });
});

describe('hotelTimeZone', () => {
  afterEach(() => {
    document.head.querySelector('meta[name="hotel-time-zone"]')?.remove();
  });

  it('reads the meta flag the frontend container renders', () => {
    const meta = document.createElement('meta');
    meta.name = 'hotel-time-zone';
    meta.content = 'Europe/London';
    document.head.append(meta);
    expect(hotelTimeZone()).toBe('Europe/London');
  });

  it('ignores an invalid zone', () => {
    const meta = document.createElement('meta');
    meta.name = 'hotel-time-zone';
    meta.content = 'Not/AZone';
    document.head.append(meta);
    expect(hotelTimeZone()).toBe('Asia/Jerusalem');
  });
});

describe('date arithmetic', () => {
  it.each([
    ['2027-01-10', true],
    ['2027-02-29', false],
    ['2028-02-29', true],
    ['2027-1-10', false],
    ['', false],
  ])('isIsoDate(%s) is %s', (value, expected) => {
    expect(isIsoDate(value)).toBe(expected);
  });

  it('adds days across months and daylight-saving changes', () => {
    expect(addDays('2027-03-25', 7)).toBe('2027-04-01');
    expect(addDays('2027-01-01', -1)).toBe('2026-12-31');
  });

  it('clamps months like DateOnly.AddMonths', () => {
    expect(addMonths('2026-08-31', 18)).toBe('2028-02-29');
    expect(addMonths('2026-12-07', 18)).toBe('2028-06-07');
  });

  it('counts nights', () => {
    expect(nightsBetween('2027-03-25', '2027-04-01')).toBe(7);
  });
});
