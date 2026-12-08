import { useInfiniteQuery } from '@tanstack/react-query';
import { Alert, Button, Empty, Result, Skeleton, Tabs } from 'antd';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { getGuestBookings } from '../../api/generated/guests/guests.ts';
import type { Booking } from '../../api/generated/model/index.ts';
import type { ApiError } from '../../api/problem.ts';
import { queryKeys } from '../../api/queryKeys.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { formatMoney, formatStayDate, roomTypeLabel } from '../../shared/lib/format.ts';
import { hotelToday } from '../../shared/lib/hotelTime.ts';
import { isUuid } from '../../shared/lib/ids.ts';
import { BookingStatusTag } from '../../shared/ui/BookingStatusTag.tsx';
import { useRealtime } from '../../realtime/context.ts';
import { LiveStatus } from '../../realtime/LiveStatus.tsx';
import { useHotelName } from '../hotels/useHotels.ts';
import { useAuth } from '../auth/session.ts';
import { useViewer } from '../../pwa/context.ts';
import { useOnline } from '../../pwa/online.ts';
import { OfflineUnavailable, SavedAt } from '../../pwa/OfflineNotes.tsx';
import { GuestDataSection } from './GuestDataSection.tsx';
import styles from './GuestPage.module.css';
import { groupHistory, type HistoryGroup } from './history.ts';

/** How long a live-update notice stays (F-66). */
const NOTICE_MS = 8_000;

/** The API's largest page: one request covers almost every guest; more pages load on demand. */
const PAGE_SIZE = 100;
const MAX_PAGE = 10_000;

/**
 * `/guest/:id` (F-23, R-22): the guest's booking history in Upcoming / Past / Cancelled tabs, each row linking to
 * `/booking/:id`. The owner guest and staff can open it; the API answers 403 for anyone else.
 */
export function GuestPage() {
  const { id = '' } = useParams();
  const validId = isUuid(id);
  const { t } = useTranslation('guest');
  const { session } = useAuth();
  const viewer = useViewer();
  const online = useOnline();
  const navigate = useNavigate();
  const today = useMemo(() => hotelToday(), []);
  const [tab, setTab] = useState<HistoryGroup>('upcoming');

  const query = useInfiniteQuery<
    Awaited<ReturnType<typeof getGuestBookings>>,
    ApiError,
    { pages: Awaited<ReturnType<typeof getGuestBookings>>[] },
    readonly unknown[],
    number
  >({
    queryKey: [...queryKeys.guestBookings(id), { pageSize: PAGE_SIZE }],
    queryFn: ({ pageParam, signal }) => getGuestBookings(id, { page: pageParam, pageSize: PAGE_SIZE }, { signal }),
    initialPageParam: 1,
    // Counted from the pages already loaded, not the server's page fields, and capped at the API's 10000.
    getNextPageParam: (last, all) =>
      all.length * PAGE_SIZE < last.totalCount && all.length < MAX_PAGE ? all.length + 1 : undefined,
    enabled: validId,
    staleTime: 30_000,
  });

  const bookings = useMemo(() => query.data?.pages.flatMap((page) => page.items) ?? [], [query.data]);
  const history = useMemo(() => groupHistory(bookings, today), [bookings, today]);
  const total = query.data?.pages[0]?.totalCount ?? 0;
  const liveNotice = useLiveNotice(bookings);

  if (!validId || query.error?.status === 404) return <GuestProblem kind="notFound" />;
  if (query.error?.status === 403) return <GuestProblem kind="forbidden" />;

  // F-67: offline without a session, the owner of the saved bookings (read-only).
  const ownName = viewer?.guestId === id ? viewer.username : null;
  // F-62: only on the guest's own page and with a session; an Admin uses the API (ADR 0015).
  const dataSection = ownName && session ? <GuestDataSection guestId={id} /> : null;
  const header = (
    <header className={styles.header}>
      <h1 className={styles.title}>{ownName ? t('titleOwn', { username: ownName }) : t('titleStaff')}</h1>
      <p className={styles.subtitle}>{ownName ? t('subtitle') : t('subtitleStaff', { id })}</p>
      {/* F-70: the owner edits, Staff and Admins read; not kept offline, so online only. */}
      {session && online && (
        <Link to={`/guest/${id}/preferences`} className={styles.headerLink}>
          {t('link', { ns: 'preferences' })}
        </Link>
      )}
      {/* F-71: points and tier, served by loyalty-api (full mode). */}
      {session && online && (
        <Link to={`/guest/${id}/loyalty`} className={styles.headerLink}>
          {t('loyaltyLink')}
        </Link>
      )}
      <LiveStatus />
      <SavedAt updatedAt={query.dataUpdatedAt} />
      <p aria-live="polite" className={styles.notice}>
        {liveNotice}
      </p>
    </header>
  );

  if (query.error && !query.data) {
    return (
      <div className={styles.page}>
        {header}
        <Alert
          type="error"
          showIcon
          role="alert"
          title={`${t('loadFailed')} ${errorMessage(query.error)}`}
          description={t('supportId', { ns: 'common', id: query.error.correlationId })}
          action={<Button onClick={() => void query.refetch()}>{t('retry')}</Button>}
        />
      </div>
    );
  }

  if (!query.data && !online) {
    // F-67: offline and not saved on this device.
    return (
      <div className={styles.page}>
        {header}
        <OfflineUnavailable />
      </div>
    );
  }

  if (!query.data) {
    return (
      <div className={styles.page}>
        {header}
        <div aria-busy="true" aria-label={t('loading')} className={styles.list}>
          {[0, 1, 2].map((key) => (
            <div key={key} className={styles.item}>
              <Skeleton active title={false} paragraph={{ rows: 2 }} />
            </div>
          ))}
        </div>
      </div>
    );
  }

  if (total === 0) {
    return (
      <div className={styles.page}>
        {header}
        <Empty
          className={styles.empty}
          description={
            <>
              <strong>{t('emptyAll')}</strong>
              <br />
              {t('emptyAllHint')}
            </>
          }
        >
          <Button type="primary" onClick={() => void navigate('/search')}>
            {t('searchCta')}
          </Button>
        </Empty>
        {dataSection}
      </div>
    );
  }

  const groups: readonly HistoryGroup[] = ['upcoming', 'past', 'cancelled'];

  return (
    <div className={styles.page}>
      {header}
      <Tabs
        activeKey={tab}
        onChange={(key) => {
          setTab(key as HistoryGroup);
        }}
        aria-label={t('tabs.label')}
        items={groups.map((group) => ({
          key: group,
          label: t(`tabs.${group}`, { count: history[group].length }),
          children: <BookingList bookings={history[group]} empty={t(`emptyTab.${group}`)} />,
        }))}
      />
      {query.hasNextPage && (
        <div className={styles.more}>
          <p aria-live="polite">{t('shown', { shown: bookings.length, total })}</p>
          <Button loading={query.isFetchingNextPage} disabled={!online} onClick={() => void query.fetchNextPage()}>
            {t('loadMore')}
          </Button>
        </div>
      )}
      {dataSection}
    </div>
  );
}

/**
 * F-66: the provider re-reads the history on every push; this says so when a listed booking changed. Pushes about
 * other guests' bookings (staff see the whole hotel) and new bookings are not announced.
 */
function useLiveNotice(bookings: readonly Booking[]): string {
  const { t } = useTranslation('guest');
  const { subscribe } = useRealtime();
  const [notice, setNotice] = useState('');
  const listed = useRef(bookings);
  useEffect(() => {
    listed.current = bookings;
  }, [bookings]);
  useEffect(
    () =>
      subscribe((change) => {
        const booking = listed.current.find((item) => item.id === change.bookingId);
        if (!booking) return;
        const text = t(change.status === 'Cancelled' ? 'live.cancelled' : 'live.updated', {
          number: booking.roomNumber,
        });
        setNotice(text);
        // Cleared again, so the text does not go stale and the next change is announced afresh.
        window.setTimeout(() => {
          setNotice((current) => (current === text ? '' : current));
        }, NOTICE_MS);
      }),
    [subscribe, t],
  );
  return notice;
}

function BookingList({ bookings, empty }: { readonly bookings: readonly Booking[]; readonly empty: string }) {
  const { t } = useTranslation('guest');
  const nameOf = useHotelName();
  if (bookings.length === 0) return <p className={styles.emptyTab}>{empty}</p>;

  return (
    <ul className={styles.list}>
      {/* Ids become link paths, so only UUIDs (ADR 0017) are listed. */}
      {bookings
        .filter((booking) => isUuid(booking.id))
        .map((booking) => {
          const from = formatStayDate(booking.checkIn);
          const to = formatStayDate(booking.checkOut);
          return (
            <li key={booking.id}>
              <Link to={`/booking/${booking.id}`} className={styles.item}>
                <span className={styles.itemHead}>
                  <strong>
                    {t('item.title', { number: booking.roomNumber, type: roomTypeLabel(booking.roomType) })}
                  </strong>
                  <BookingStatusTag status={booking.status} />
                </span>
                <span className={styles.itemHotel}>
                  {t('item.hotel')} <bdi>{nameOf(booking.hotelId)}</bdi>
                </span>
                <span className={styles.itemBody}>
                  <span>
                    {t('item.stay', { from, to })} · {t('item.nights', { count: booking.nights })}
                  </span>
                  <strong>{formatMoney(booking.totalAmount, booking.currency)}</strong>
                </span>
              </Link>
            </li>
          );
        })}
    </ul>
  );
}

function GuestProblem({ kind }: { readonly kind: 'notFound' | 'forbidden' }) {
  const { t } = useTranslation('guest');
  const navigate = useNavigate();
  return (
    <Result
      status={kind === 'notFound' ? '404' : '403'}
      title={<h1 className={styles.problemTitle}>{t(`${kind}.title`)}</h1>}
      subTitle={t(`${kind}.body`)}
      extra={
        <Button type="primary" onClick={() => void navigate('/search')}>
          {t('searchCta')}
        </Button>
      }
    />
  );
}
