import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useLocation, useNavigate } from 'react-router';
import { useCreateBooking } from '../../api/generated/bookings/bookings.ts';
import type { AvailableRoom } from '../../api/generated/model/index.ts';
import { isApiError } from '../../api/problem.ts';
import { queryKeys } from '../../api/queryKeys.ts';
import type { StayDates } from '../../shared/forms/stayDates.ts';
import { useAuth } from '../auth/session.ts';

export type BookAccess = 'signIn' | 'book' | 'notGuest';

/**
 * **Book** on a room card (R-20): signed-out users go to login and come back to the same results; a guest's booking
 * primes `['booking', id]`, refreshes availability and the guest's history, then opens `/booking/:id`.
 * A 409 `room_unavailable` (someone was faster) refreshes the list so the taken room disappears.
 */
export function useBookRoom(stay: StayDates, hotelId: number) {
  const { session } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const client = useQueryClient();
  const [failedRoom, setFailedRoom] = useState<AvailableRoom | null>(null);

  const create = useCreateBooking({
    mutation: {
      onSuccess: (booking) => {
        client.setQueryData(queryKeys.booking(booking.id), booking);
        void client.invalidateQueries({ queryKey: queryKeys.availability() });
        void client.invalidateQueries({ queryKey: queryKeys.guestBookings(booking.guestId) });
        void navigate(`/booking/${booking.id}`);
      },
      onError: (error) => {
        if (isApiError(error) && error.code === 'room_unavailable') {
          void client.invalidateQueries({ queryKey: queryKeys.availability() });
        }
      },
    },
  });

  const access: BookAccess = !session ? 'signIn' : session.role === 'Guest' ? 'book' : 'notGuest';

  const book = (room: AvailableRoom) => {
    if (access === 'signIn') {
      void navigate(`/login?returnTo=${encodeURIComponent(`${location.pathname}${location.search}`)}`);
      return;
    }
    if (access !== 'book' || create.isPending) return;
    setFailedRoom(room);
    create.mutate({ data: { roomId: room.roomId, checkIn: stay.checkIn, checkOut: stay.checkOut, hotelId } });
  };

  return {
    access,
    book,
    pendingRoomId: create.isPending ? create.variables.data.roomId : null,
    /** The last failure and the room it was for; transient failures are reported by the global notifier. */
    failure: create.isError && !create.error.isTransient ? { room: failedRoom, error: create.error } : null,
    clearFailure: create.reset,
  };
}
