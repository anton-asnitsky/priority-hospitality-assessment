import { useEffect, useRef, useState } from 'react';
import type { SetURLSearchParams } from 'react-router';
import { RoomType } from '../../api/generated/model/roomType.ts';
import { useAuth } from '../auth/session.ts';
import { useOnline } from '../../pwa/online.ts';
import { usePreferences } from './usePreferences.ts';

const FILTER_PARAMS = ['roomType', 'minPrice', 'maxPrice'] as const;
const ROOM_TYPES: readonly string[] = Object.values(RoomType);

/**
 * F-70: "preferences pre-fill search filters". When a signed-in guest opens `/search` with no filters in the URL,
 * their preferred room type becomes the room filter, once per visit (`replace`, so Back does not undo it). A link
 * that already carries filters, or a filter the guest clears afterwards, is never overridden.
 * @returns the room type that was filled in, or null.
 */
export function usePreferredRoomType(params: URLSearchParams, setParams: SetURLSearchParams): RoomType | null {
  const { session } = useAuth();
  const online = useOnline();
  const guestId = session?.role === 'Guest' ? session.guestId : null;
  // Decided on the first render: only a visit that starts without filters is pre-filled.
  const [eligible] = useState(() => FILTER_PARAMS.every((name) => !params.has(name)));
  const query = usePreferences(guestId ?? '', guestId !== null && online && eligible);
  // undefined until decided; then the room type to fill in, or null for none.
  const [filled, setFilled] = useState<RoomType | null | undefined>(undefined);
  if (filled === undefined && eligible && query.isSuccess) {
    const preferred = query.data.roomType;
    setFilled(preferred && ROOM_TYPES.includes(preferred) ? preferred : null);
  }

  const applied = useRef(false);
  useEffect(() => {
    if (!filled || applied.current) return;
    applied.current = true;
    setParams(
      (current) => {
        if (FILTER_PARAMS.some((name) => current.has(name))) return current;
        const next = new URLSearchParams(current);
        next.append('roomType', filled);
        return next;
      },
      { replace: true },
    );
  }, [filled, setParams]);

  return filled ?? null;
}
