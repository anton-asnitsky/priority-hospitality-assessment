import { useTranslation } from 'react-i18next';
import { useListHotels } from '../../api/generated/hotels/hotels.ts';
import { hotelName } from './hotels.ts';

/**
 * F-72: the hotel list is public reference data (cached for 5 minutes by the API). A failure is not an error for the
 * page: callers fall back to hotel 1 and to "Hotel {id}".
 */
export function useHotels() {
  const query = useListHotels({ query: { staleTime: 300_000, meta: { silent: true } } });
  return { hotels: query.data?.hotels, status: query.status };
}

/** F-72: `nameOf(hotelId)` for booking rows; "Hotel {id}" when the list is missing or lacks the id. */
export function useHotelName() {
  const { t } = useTranslation('common');
  const { hotels } = useHotels();
  return (hotelId: number) => hotelName(hotels, hotelId, t('hotel.fallback', { id: hotelId }));
}
