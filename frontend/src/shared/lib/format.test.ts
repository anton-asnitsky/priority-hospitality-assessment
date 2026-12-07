import { describe, expect, it } from 'vitest';
import { codeMessage } from './errors.ts';
import { formatMoney, roomTypeLabel } from './format.ts';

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
