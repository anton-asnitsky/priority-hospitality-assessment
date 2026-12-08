import { useQueryClient } from '@tanstack/react-query';
import { useGetGuestPreferences, useUpdateGuestPreferences } from '../../api/generated/guests/guests.ts';
import type { GuestPreferences } from '../../api/generated/model/index.ts';
import { queryKeys } from '../../api/queryKeys.ts';

/**
 * F-70: a guest's preferences under `['guest', id, 'preferences']` (frontend.md section 2). Kept in memory only: the
 * offline snapshot never saves them (T-20), and the API answers `no-store`.
 */
export function usePreferences(guestId: string, enabled = true) {
  return useGetGuestPreferences(guestId, {
    query: { queryKey: queryKeys.guestPreferences(guestId), enabled, staleTime: 60_000 },
  });
}

/** Saves the guest's own preferences; the answer replaces the cached ones. */
export function useSavePreferences(guestId: string) {
  const client = useQueryClient();
  return useUpdateGuestPreferences({
    mutation: {
      onSuccess: (saved) => {
        client.setQueryData(queryKeys.guestPreferences(guestId), saved);
      },
    },
  });
}

/** True when the guest has saved nothing (the API sends empty preferences then). */
export function isEmptyPreferences(preferences: GuestPreferences): boolean {
  return (
    preferences.roomType === null &&
    preferences.floor === null &&
    preferences.bedType === null &&
    preferences.dietaryRestrictions.length === 0
  );
}
