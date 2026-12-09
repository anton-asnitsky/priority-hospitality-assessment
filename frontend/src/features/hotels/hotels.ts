import type { Hotel } from '../../api/generated/model/index.ts';

/** The hotel every endpoint assumes when no `hotelId` is sent (F-72). */
export const DEFAULT_HOTEL_ID = 1;

const HOTEL_ID = /^[1-9]\d{0,8}$/;

/** A hotel id from the URL; anything that is not a positive integer is the default hotel. */
export function parseHotelId(value: string | null): number {
  return value !== null && HOTEL_ID.test(value) ? Number(value) : DEFAULT_HOTEL_ID;
}

/** The URL with the hotel written (the default hotel is the absence of the parameter). */
export function withHotel(params: URLSearchParams, hotelId: number): URLSearchParams {
  const next = new URLSearchParams(params);
  if (hotelId === DEFAULT_HOTEL_ID) next.delete('hotelId');
  else next.set('hotelId', String(hotelId));
  return next;
}

/** The hotel's name, or the fallback ("Hotel {id}") while the list is missing or does not know the id. */
export function hotelName(hotels: readonly Hotel[] | undefined, hotelId: number, fallback: string): string {
  return hotels?.find((hotel) => hotel.id === hotelId)?.name ?? fallback;
}
