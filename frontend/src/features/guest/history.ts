import type { Booking } from '../../api/generated/model/index.ts';

export type HistoryGroup = 'upcoming' | 'past' | 'cancelled';

export interface History {
  readonly upcoming: readonly Booking[];
  readonly past: readonly Booking[];
  readonly cancelled: readonly Booking[];
}

/**
 * Splits the history the way a guest thinks about it, by the hotel's today (D-09):
 * cancelled bookings; stays not yet over (check-out after today), soonest first; and past stays, newest first.
 * The API already sorts by check-in descending.
 */
export function groupHistory(bookings: readonly Booking[], today: string): History {
  const upcoming: Booking[] = [];
  const past: Booking[] = [];
  const cancelled: Booking[] = [];
  for (const booking of bookings) {
    if (booking.status === 'Cancelled') cancelled.push(booking);
    else if (booking.checkOut > today && booking.status !== 'CheckedOut') upcoming.push(booking);
    else past.push(booking);
  }
  upcoming.reverse();
  return { upcoming, past, cancelled };
}
