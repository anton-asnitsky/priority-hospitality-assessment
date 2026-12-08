import { keepPreviousData } from '@tanstack/react-query';
import { Alert } from 'antd';
import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { useSearchAvailability } from '../../api/generated/rooms/rooms.ts';
import { fieldErrorCodes } from '../../api/problem.ts';
import { queryKeys } from '../../api/queryKeys.ts';
import { stayDatesSchema, type StayDates } from '../../shared/forms/stayDates.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { hotelToday } from '../../shared/lib/hotelTime.ts';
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

export function SearchPage() {
  const { t } = useTranslation('search');
  const [params, setParams] = useSearchParams();
  const today = useMemo(() => hotelToday(), []);
  const online = useOnline();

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
    { checkin: checkIn, checkout: checkOut, ...filterParams(filters) },
    {
      query: {
        queryKey: queryKeys.availability(checkIn, checkOut, filtersKey),
        enabled: stayValid,
        staleTime: 15_000,
        // Keeps the previous cards on screen while a refresh after a 409 runs; new filters show the skeleton instead,
        // so no card that does not match them is ever on screen.
        placeholderData: (previous, previousQuery) =>
          previousQuery?.queryKey[1] === checkIn &&
          previousQuery.queryKey[2] === checkOut &&
          previousQuery.queryKey[3] === filtersKey
            ? keepPreviousData(previous)
            : undefined,
      },
    },
  );
  const booking = useBookRoom(stay ?? { checkIn, checkOut });
  const serverErrors = useMemo(() => fieldErrorCodes(availability.error), [availability.error]);

  const onSearch = (dates: StayDates) => {
    booking.clearFailure();
    // A new stay keeps the filters (F-61).
    setParams(withFilters(new URLSearchParams({ checkin: dates.checkIn, checkout: dates.checkOut }), filters));
    if (dates.checkIn === checkIn && dates.checkOut === checkOut) void availability.refetch();
  };

  const onFilter = (next: RoomFilters) => {
    booking.clearFailure();
    setParams(withFilters(params, next));
  };

  const results = availability.data;
  const failure = booking.failure;

  return (
    <div className={styles.page}>
      <h1 className={styles.title}>{t('title')}</h1>
      <p className={styles.intro}>{t('intro')}</p>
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
