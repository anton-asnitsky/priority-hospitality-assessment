/**
 * Query keys of frontend.md section 2, used instead of the generated URL-shaped keys so a mutation can invalidate a
 * whole family (`['availability']`, `['guest', id, 'bookings']`).
 */
export const queryKeys = {
  availability: (checkIn?: string, checkOut?: string, filters = '', hotelId = 1) =>
    checkIn && checkOut
      ? (['availability', checkIn, checkOut, filters, hotelId] as const)
      : (['availability'] as const),
  booking: (id: string) => ['booking', id] as const,
  guestBookings: (guestId: string) => ['guest', guestId, 'bookings'] as const,
  /** F-70: never saved for offline use (special-category data, T-20); see `pwa/persistence.ts`. */
  guestPreferences: (guestId: string) => ['guest', guestId, 'preferences'] as const,
};
