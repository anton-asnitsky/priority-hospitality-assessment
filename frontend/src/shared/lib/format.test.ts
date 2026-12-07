import { describe, expect, it } from 'vitest';
import { codeMessage } from './errors.ts';
import { formatInstant, formatMoney, formatStayDate, roomTypeLabel } from './format.ts';

describe('formatMoney', () => {
  it('formats the API currency', () => {
    expect(formatMoney(300, 'USD')).toBe('$300.00');
  });

  it('falls back to the plain amount for a malformed currency', () => {
    expect(formatMoney(300, 'not a currency')).toBe('300.00');
  });
});

describe('roomTypeLabel', () => {
  it.each([
    ['Deluxe', 'Deluxe'],
    ['Penthouse', 'Penthouse'],
    ['common:brand', 'Room'],
    ['<b>Suite</b>', 'Room'],
  ])('shows %s as %s', (type, label) => {
    expect(roomTypeLabel(type)).toBe(label);
  });
});

describe('codeMessage', () => {
  it('maps known codes and refuses i18next key tricks', () => {
    expect(codeMessage('room_unavailable')).toBe('This room is no longer available for these dates.');
    expect(codeMessage('common:brand')).toBe('Something went wrong. Please try again.');
  });
});

describe('dates', () => {
  it('shows a stay date without any time-zone shift', () => {
    expect(formatStayDate('2027-01-10')).toBe('Jan 10, 2027');
  });

  it('shows an instant in the hotel time zone', () => {
    expect(formatInstant('2027-01-09T22:30:00Z', 'Asia/Jerusalem')).toBe('Jan 10, 2027, 12:30 AM');
  });

  it('does not throw on out-of-range values', () => {
    expect(formatStayDate('300000-01-01')).toBe('300000-01-01');
    expect(formatInstant('not a date')).toBe('');
  });
});
