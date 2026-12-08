import { describe, expect, it } from 'vitest';
import type { Booking } from '../../api/generated/model/index.ts';
import { groupHistory } from './history.ts';

function stay(id: string, checkIn: string, checkOut: string, status: Booking['status'] = 'Confirmed'): Booking {
  return {
    id,
    guestId: 'g',
    hotelId: 1,
    roomId: 1,
    roomNumber: '101',
    roomType: 'Standard',
    checkIn,
    checkOut,
    nights: 1,
    status,
    totalAmount: 100,
    currency: 'USD',
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
  };
}

describe('groupHistory', () => {
  it('splits by the hotel today and puts the soonest upcoming stay first', () => {
    const today = '2027-01-10';
    // API order: check-in descending.
    const history = groupHistory(
      [
        stay('far', '2027-03-01', '2027-03-03'),
        stay('soon', '2027-01-20', '2027-01-22'),
        stay('cancelled', '2027-01-15', '2027-01-16', 'Cancelled'),
        stay('current', '2027-01-09', '2027-01-12', 'CheckedIn'),
        stay('ends-today', '2027-01-08', '2027-01-10'),
        stay('old', '2026-12-01', '2026-12-03', 'CheckedOut'),
      ],
      today,
    );

    expect(history.upcoming.map((b) => b.id)).toEqual(['current', 'soon', 'far']);
    expect(history.past.map((b) => b.id)).toEqual(['ends-today', 'old']);
    expect(history.cancelled.map((b) => b.id)).toEqual(['cancelled']);
  });
});
