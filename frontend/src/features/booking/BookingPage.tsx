import { Alert, Button, Result, Skeleton } from 'antd';
import { useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { useGetBooking } from '../../api/generated/bookings/bookings.ts';
import type { Booking } from '../../api/generated/model/index.ts';
import { queryKeys } from '../../api/queryKeys.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { formatInstant, formatMoney, formatStayDate, roomTypeLabel } from '../../shared/lib/format.ts';
import { hotelToday } from '../../shared/lib/hotelTime.ts';
import { isUuid } from '../../shared/lib/ids.ts';
import { BookingStatusTag } from '../../shared/ui/BookingStatusTag.tsx';
import { useBookingChanged } from '../../realtime/context.ts';
import { LiveStatus } from '../../realtime/LiveStatus.tsx';
import { useViewer } from '../../pwa/context.ts';
import { useHotelName, useHotels } from '../hotels/useHotels.ts';
import { useAuth } from '../auth/session.ts';
import { GuestPreferencesCard } from '../preferences/GuestPreferencesCard.tsx';
import { useOnline } from '../../pwa/online.ts';
import { ChangesUnavailable, OfflineUnavailable, SavedAt } from '../../pwa/OfflineNotes.tsx';
import styles from './BookingPage.module.css';
import { CancelBookingSection } from './CancelBookingSection.tsx';
import { EditDatesSection } from './EditDatesSection.tsx';

/** Same rule as the API's `Booking.IsModifiable`: Confirmed, and check-in after the hotel's today (D-09). */
function isModifiable(booking: Booking, today: string): boolean {
  return booking.status === 'Confirmed' && booking.checkIn > today;
}

/** A push this soon after the page's own change is that change coming back, not news from elsewhere. */
const OWN_CHANGE_ECHO_MS = 10_000;
/** How long a live-update notice stays. */
const LIVE_NOTICE_MS = 8_000;

/**
 * `/booking/:id` (F-22, R-21): details and status, **Edit dates** and **Cancel booking** while the booking can still
 * change, read-only otherwise. 404 and 403 get their own pages; other failures a banner with Retry.
 */
export function BookingPage() {
  const { id = '' } = useParams();
  const validId = isUuid(id);
  const [notice, setNotice] = useState('');
  const { t } = useTranslation('booking');
  const online = useOnline();
  const { session } = useAuth();
  const ownChangeAt = useRef(0);
  const markOwnChange = () => {
    ownChangeAt.current = Date.now();
  };

  // F-66: the provider has already invalidated the booking, so it re-renders with the latest data; say why.
  useBookingChanged(id, (change) => {
    // A real change from another device inside this window is still shown, just not announced.
    if (Date.now() - ownChangeAt.current < OWN_CHANGE_ECHO_MS) return;
    const text = change.status === 'Cancelled' ? t('live.cancelled') : t('live.updated');
    setNotice(text);
    // Cleared again, so the text does not go stale and the next change is announced afresh.
    window.setTimeout(() => {
      setNotice((current) => (current === text ? '' : current));
    }, LIVE_NOTICE_MS);
  });

  const query = useGetBooking(id, {
    query: { queryKey: queryKeys.booking(id), enabled: validId, staleTime: 30_000 },
  });

  const { hotels } = useHotels();
  const nameOf = useHotelName();
  // D-09: "today" is the booking's hotel's today (the default zone until the booking and the list have loaded).
  const hotelZone = hotels?.find((hotel) => hotel.id === query.data?.hotelId)?.timeZone;
  const today = useMemo(() => hotelToday(undefined, hotelZone), [hotelZone]);

  if (!validId || query.error?.status === 404) return <BookingProblem kind="notFound" />;
  if (query.error?.status === 403) return <BookingProblem kind="forbidden" />;

  if (query.error && !query.data) {
    return (
      <div className={styles.page}>
        <BackLink />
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

  const booking = query.data;
  if (!booking && !online) {
    // F-67: offline and not saved on this device; the query waits for the connection instead of failing.
    return (
      <div className={styles.page}>
        <BackLink />
        <OfflineUnavailable />
      </div>
    );
  }
  if (!booking) {
    return (
      <div className={styles.page} aria-busy="true" aria-label={t('loading')}>
        <Skeleton active title paragraph={{ rows: 6 }} />
      </div>
    );
  }

  const modifiable = isModifiable(booking, today);

  return (
    <div className={styles.page}>
      <BackLink />
      <header className={styles.header}>
        <h1 className={styles.title}>{t('title', { number: booking.roomNumber })}</h1>
        <BookingStatusTag status={booking.status} large />
        <LiveStatus />
        <SavedAt updatedAt={query.dataUpdatedAt} />
      </header>

      <p aria-live="polite" className={styles.notice}>
        {notice}
      </p>

      <section aria-labelledby="details-heading" className={styles.section}>
        <h2 id="details-heading" className={styles.sectionTitle}>
          {t('details.heading')}
        </h2>
        <dl className={styles.details}>
          <dt>{t('details.hotel')}</dt>
          <dd>{nameOf(booking.hotelId)}</dd>
          <dt>{t('details.room')}</dt>
          <dd>
            {booking.roomNumber} · {roomTypeLabel(booking.roomType)}
          </dd>
          <dt>{t('details.stay')}</dt>
          <dd>
            {t('details.stayValue', { from: formatStayDate(booking.checkIn), to: formatStayDate(booking.checkOut) })}
            {' · '}
            {t('details.nights', { count: booking.nights })}
          </dd>
          <dt>{t('details.total')}</dt>
          <dd>
            <strong>{formatMoney(booking.totalAmount, booking.currency)}</strong>
          </dd>
          <dt>{t('details.created')}</dt>
          <dd>{formatInstant(booking.createdAt)}</dd>
          {booking.updatedAt !== booking.createdAt && (
            <>
              <dt>{t('details.updated')}</dt>
              <dd>{formatInstant(booking.updatedAt)}</dd>
            </>
          )}
        </dl>
      </section>

      {/* F-70: the guest's preferences for Staff and Admins; never kept offline (T-20). */}
      {online && (session?.role === 'Staff' || session?.role === 'Admin') && (
        <GuestPreferencesCard guestId={booking.guestId} />
      )}

      {modifiable && !online ? (
        <ChangesUnavailable />
      ) : modifiable ? (
        <>
          <EditDatesSection
            booking={booking}
            today={today}
            onSaved={() => {
              markOwnChange();
              setNotice(t('edit.saved'));
            }}
            onStarted={() => {
              markOwnChange();
              setNotice('');
            }}
          />
          <CancelBookingSection
            booking={booking}
            onStarted={markOwnChange}
            onCancelled={() => {
              markOwnChange();
              setNotice(t('cancel.done'));
            }}
          />
        </>
      ) : (
        <Alert
          type="info"
          showIcon
          title={booking.status === 'Cancelled' ? t('readOnly.cancelled') : t('readOnly.closed')}
        />
      )}
    </div>
  );
}

function BackLink() {
  const { t } = useTranslation('booking');
  const viewer = useViewer();
  return viewer?.guestId ? (
    <Link to={`/guest/${viewer.guestId}`} className={styles.back}>
      {t('back')}
    </Link>
  ) : (
    <Link to="/search" className={styles.back}>
      {t('backToSearch')}
    </Link>
  );
}

function BookingProblem({ kind }: { readonly kind: 'notFound' | 'forbidden' }) {
  const { t } = useTranslation('booking');
  const navigate = useNavigate();
  return (
    <Result
      status={kind === 'notFound' ? '404' : '403'}
      title={<h1 className={styles.problemTitle}>{t(`${kind}.title`)}</h1>}
      subTitle={t(`${kind}.body`)}
      extra={
        <Button type="primary" onClick={() => void navigate('/search')}>
          {t('searchRooms')}
        </Button>
      }
    />
  );
}
