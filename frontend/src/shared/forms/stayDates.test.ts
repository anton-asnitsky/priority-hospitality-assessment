import { describe, expect, it } from 'vitest';
import { stayDatesSchema } from './stayDates.ts';

const TODAY = '2027-01-10';
const schema = stayDatesSchema(TODAY);

function errors(checkIn: string, checkOut: string): Record<string, string | undefined> {
  const result = schema.safeParse({ checkIn, checkOut });
  if (result.success) return {};
  return Object.fromEntries(result.error.issues.map((issue) => [String(issue.path[0]), issue.message]));
}

// Boundary cases of the API's StayDatesValidator: the SPA must accept and reject the same stays.
describe('stayDatesSchema', () => {
  it.each([
    ['today, one night', TODAY, '2027-01-11'],
    ['30 nights', TODAY, '2027-02-09'],
    ['last day of the 18-month horizon', '2028-07-10', '2028-07-11'],
  ])('accepts %s', (_, checkIn, checkOut) => {
    expect(errors(checkIn, checkOut)).toEqual({});
  });

  it.each([
    ['check-in yesterday', '2027-01-09', '2027-01-11', 'checkIn', 'Choose a check-in date from today onwards.'],
    ['check-in past the horizon', '2028-07-11', '2028-07-12', 'checkIn', 'Bookings open 18 months ahead.'],
    ['check-out on check-in', TODAY, TODAY, 'checkOut', 'Check-out must be after check-in.'],
    ['check-out before check-in', '2027-01-12', '2027-01-11', 'checkOut', 'Check-out must be after check-in.'],
    ['31 nights', TODAY, '2027-02-10', 'checkOut', 'Stays are limited to 30 nights.'],
    ['a date that does not exist', '2027-02-30', '2027-03-02', 'checkIn', 'Enter a real date.'],
    ['missing check-in', '', '2027-01-11', 'checkIn', 'Choose a check-in date.'],
    ['missing check-out', TODAY, '', 'checkOut', 'Choose a check-out date.'],
  ])('rejects %s', (_, checkIn, checkOut, field, message) => {
    expect(errors(checkIn, checkOut)[field]).toBe(message);
  });
});
