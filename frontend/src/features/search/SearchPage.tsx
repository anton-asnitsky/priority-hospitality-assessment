import { keepPreviousData } from '@tanstack/react-query';
import { Alert } from 'antd';
import { lazy, Suspense, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { useSearchAvailability } from '../../api/generated/rooms/rooms.ts';
import { fieldErrorCodes } from '../../api/problem.ts';
import { queryKeys } from '../../api/queryKeys.ts';
import { stayDatesSchema, type StayDates } from '../../shared/forms/stayDates.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { hotelToday } from '../../shared/lib/hotelTime.ts';
import fieldStyles from '../../shared/ui/DateField.module.css';
import { StayDatesForm } from '../../shared/ui/StayDatesForm.tsx';
import {
  filterKey,
  filterParams,
  filtersFromParams,
  hasFilters,
  NO_FILTERS,
  withFilters,
  type RoomFilters,
} from './filters.ts';
import { DEFAULT_HOTEL_ID, parseHotelId, withHotel } from '../hotels/hotels.ts';
import { useHotelName, useHotels } from '../hotels/useHotels.ts';
import { RoomFiltersForm } from './RoomFiltersForm.tsx';
import { RoomResults } from './RoomResults.tsx';
import styles from './SearchPage.module.css';
import { useBookRoom } from './useBookRoom.ts';
import { useOnline } from '../../pwa/online.ts';
import { usePreferredRoomType } from '../preferences/usePreferredRoomType.ts';

/**
 * `/search` (F-21, R-20): the stay lives in the URL (`?checkin=&checkout=`), so results survive a refresh, can be
 * shared, and back/forward works (frontend.md section 2). Searching is anonymous; booking needs a guest session.
 */
/** The API's currency when no result has been loaded yet (A-02). */
const DEFAULT_CURRENCY = 'USD';

/** F-72: the selector is its own chunk, so it costs nothing in the /search initial JS budget. */
const HotelSelect = lazy(() => import('../hotels/HotelSelect.tsx'));

export function SearchPage() {
  const { t } = useTranslation('search');
  const [params, setParams] = useSearchParams();
  const online = useOnline();

  // F-72: a hand-edited hotelId is the default hotel; one the list does not know is too (no request for it).
  const { hotels, status: hotelsStatus } = useHotels();
  const nameOf = useHotelName();
  const requestedHotelId = parseHotelId(params.get('hotelId'));
  const hotelsSettled = hotelsStatus !== 'pending';
  const selectedHotel = hotels?.find((hotel) => hotel.id === requestedHotelId);
  const hotelId = selectedHotel ? requestedHotelId : DEFAULT_HOTEL_ID;
  // Only hotel 1 can be searched before the list has answered; after a failure the page works with hotel 1.
  const hotelKnown = requestedHotelId === DEFAULT_HOTEL_ID || hotelsSettled;
  // D-09: the date pickers' "today" is the selected hotel's.
  const timeZone = (selectedHotel ?? hotels?.find((hotel) => hotel.id === DEFAULT_HOTEL_ID))?.timeZone;
  const today = useMemo(() => hotelToday(undefined, timeZone), [timeZone]);

  const checkIn = params.get('checkin') ?? '';
  const checkOut = params.get('checkout') ?? '';
  const filters = useMemo(() => filtersFromParams(params), [params]);
  // F-70: a guest's preferred room type pre-fills the room filter on a visit that starts without filters.
  const preferred = usePreferredRoomType(params, setParams);
  const showPrefilled = preferred !== null && filters.roomTypes.length === 1 && filters.roomTypes[0] === preferred;
  const filtersKey = filterKey(filters);
  const hasStay = checkIn !== '' || checkOut !== '';
  const stay = useMemo<StayDates | null>(() => (hasStay ? { checkIn, checkOut } : null), [hasStay, checkIn, checkOut]);
  const stayValid = useMemo(() => stay !== null && stayDatesSchema(today).safeParse(stay).success, [stay, today]);

  const availability = useSearchAvailability(
    {
      checkin: checkIn,
      checkout: checkOut,
      ...filterParams(filters),
      ...(hotelId === DEFAULT_HOTEL_ID ? {} : { hotelId }),
    },
    {
      query: {
        queryKey: queryKeys.availability(checkIn, checkOut, filtersKey, hotelId),
        enabled: stayValid && hotelKnown,
        staleTime: 15_000,
        // Keeps the previous cards on screen while a refresh after a 409 runs; new filters show the skeleton instead,
        // so no card that does not match them is ever on screen.
        placeholderData: (previous, previousQuery) =>
          previousQuery?.queryKey[1] === checkIn &&
          previousQuery.queryKey[2] === checkOut &&
          previousQuery.queryKey[3] === filtersKey &&
          previousQuery.queryKey[4] === hotelId
            ? keepPreviousData(previous)
            : undefined,
      },
    },
  );
  const booking = useBookRoom(stay ?? { checkIn, checkOut }, hotelId);
  const serverErrors = useMemo(() => fieldErrorCodes(availability.error), [availability.error]);

  const onSearch = (dates: StayDates) => {
    booking.clearFailure();
    // A new stay keeps the filters (F-61).
    setParams(
      withHotel(
        withFilters(new URLSearchParams({ checkin: dates.checkIn, checkout: dates.checkOut }), filters),
        hotelId,
      ),
    );
    if (dates.checkIn === checkIn && dates.checkOut === checkOut) void availability.refetch();
  };

  const onFilter = (next: RoomFilters) => {
    booking.clearFailure();
    setParams(withFilters(params, next));
  };

  const onHotel = (next: number) => {
    booking.clearFailure();
    setParams(withHotel(params, next));
  };

  // The list is shown once it has at least two hotels; while it loads the same-size placeholder holds the space.
  const showHotels = hotelsStatus === 'pending' || (hotels?.length ?? 0) > 1;
  const results = availability.data;
  const failure = booking.failure;

  return (
    <div className={styles.page}>
      <h1 className={styles.title}>{t('title')}</h1>
      <p className={styles.intro}>{t('intro')}</p>
      {requestedHotelId !== DEFAULT_HOTEL_ID && hotelsSettled && !selectedHotel && (
        <p role="status" className={styles.fallbackNotice}>
          {t('hotel.fallbackNotice')}
        </p>
      )}
      {showHotels && (
        <div className={styles.hotel}>
          <Suspense fallback={<HotelSelectPlaceholder />}>
            {hotels ? <HotelSelect hotels={hotels} value={hotelId} onChange={onHotel} /> : <HotelSelectPlaceholder />}
          </Suspense>
        </div>
      )}
      <StayDatesForm
        // A new URL (back/forward, a shared link) starts the form from that stay.
        key={`${checkIn}|${checkOut}`}
        idPrefix="search"
        ariaLabel={t('title')}
        today={today}
        initial={stay}
        validateInitial={stay !== null}
        serverErrors={serverErrors}
        pending={availability.isFetching}
        submitLabel={t('submit')}
        onSubmit={onSearch}
      />

      {showPrefilled && (
        <Alert
          type="info"
          showIcon
          role="status"
          title={t('prefilled', { ns: 'preferences' })}
          className={styles.alert}
        />
      )}

      {stayValid && (
        <RoomFiltersForm
          // A new URL (back/forward, Clear) starts the form from those filters.
          key={filtersKey}
          value={filters}
          currency={results?.currency ?? DEFAULT_CURRENCY}
          onApply={onFilter}
        />
      )}

      {stayValid && (
        <section aria-labelledby="results-heading" className={styles.results}>
          <h2 id="results-heading" className={styles.resultsHeading}>
            {t('results.heading')}
          </h2>
          <p aria-live="polite" className={styles.summary}>
            {results && results.rooms.length > 0
              ? t('results.summary', {
                  count: results.rooms.length,
                  hotel: nameOf(hotelId),
                  forNights: t('results.forNights', { count: results.nights }),
                })
              : ''}
          </p>
          {booking.access === 'notGuest' && (
            <Alert type="info" showIcon title={t('room.guestsOnly')} className={styles.alert} />
          )}
          {failure && (
            <Alert
              type="error"
              showIcon
              role="alert"
              className={styles.alert}
              title={
                failure.error.code === 'room_unavailable' && failure.room
                  ? t('roomTaken', { number: failure.room.roomNumber })
                  : `${t('bookingFailed')} ${errorMessage(failure.error)}`
              }
              closable={{ onClose: booking.clearFailure }}
            />
          )}
          {!online && (
            <Alert
              type={results ? 'warning' : 'info'}
              showIcon
              title={t(results ? 'offline.searchCached' : 'offline.searchUnavailable', { ns: 'common' })}
              className={styles.alert}
            />
          )}
          {/* F-67: offline without results there is nothing to wait for (the search runs once back online). */}
          {(online || results) && (
            <RoomResults
              offline={!online}
              data={results}
              error={availability.error}
              isPending={availability.isPending}
              onRetry={() => void availability.refetch()}
              access={booking.access}
              pendingRoomId={booking.pendingRoomId}
              onBook={booking.book}
              filtered={hasFilters(filters)}
              onClearFilters={() => {
                onFilter(NO_FILTERS);
              }}
            />
          )}
        </section>
      )}
    </div>
  );
}

/** Same box as the selector (label line and 44 px control), so the chunk and the list arriving move nothing. */
function HotelSelectPlaceholder() {
  const { t } = useTranslation('search');
  return (
    <div className={fieldStyles.field} aria-busy="true">
      <span className={fieldStyles.label}>{t('hotel.label')}</span>
      <div className={fieldStyles.input} role="img" aria-label={t('hotel.label')} />
    </div>
  );
}
