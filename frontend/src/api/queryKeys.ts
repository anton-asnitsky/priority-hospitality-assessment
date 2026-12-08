/**
 * Query keys of frontend.md section 2, used instead of the generated URL-shaped keys so a mutation can invalidate a
 * whole family (`['availability']`, `['guest', id, 'bookings']`).
 */
export const queryKeys = {
  availability: (checkIn?: string, checkOut?: string, filters = '') =>
    checkIn && checkOut ? (['availability', checkIn, checkOut, filters] as const) : (['availability'] as const),
  booking: (id: string) => ['booking', id] as const,
  guestBookings: (guestId: string) => ['guest', guestId, 'bookings'] as const,
};
