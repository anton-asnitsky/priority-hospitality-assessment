import { Alert, Button, Result, Skeleton, Tag } from 'antd';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { useGetBooking } from '../../api/generated/bookings/bookings.ts';
import type { Booking } from '../../api/generated/model/index.ts';
import { queryKeys } from '../../api/queryKeys.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { formatInstant, formatMoney, formatStayDate, roomTypeLabel } from '../../shared/lib/format.ts';
import { hotelToday } from '../../shared/lib/hotelTime.ts';
import { useAuth } from '../auth/session.ts';
import styles from './BookingPage.module.css';
import { CancelBookingSection } from './CancelBookingSection.tsx';
import { EditDatesSection } from './EditDatesSection.tsx';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// Solid tags with white text: AntD's light preset tags (green text on pale green) fall below 4.5:1.
const STATUS_COLOURS = {
  Confirmed: '#2e7d32',
  Cancelled: '#616161',
  CheckedIn: '#1565c0',
  CheckedOut: '#616161',
  other: '#616161',
} as const;

const KNOWN_STATUSES = ['Confirmed', 'Cancelled', 'CheckedIn', 'CheckedOut'] as const;

/** Clients must tolerate new statuses (OpenAPI `BookingStatus`); an unknown one gets a neutral label. */
function statusKey(status: string): (typeof KNOWN_STATUSES)[number] | 'other' {
  return KNOWN_STATUSES.find((known) => known === status) ?? 'other';
}

/** Same rule as the API's `Booking.IsModifiable`: Confirmed, and check-in after the hotel's today (D-09). */
function isModifiable(booking: Booking, today: string): boolean {
  return booking.status === 'Confirmed' && booking.checkIn > today;
}

/**
 * `/booking/:id` (F-22, R-21): details and status, **Edit dates** and **Cancel booking** while the booking can still
 * change, read-only otherwise. 404 and 403 get their own pages; other failures a banner with Retry.
 */
export function BookingPage() {
  const { id = '' } = useParams();
  const validId = UUID.test(id);
  const today = useMemo(() => hotelToday(), []);
  const [notice, setNotice] = useState('');
  const { t } = useTranslation('booking');

  const query = useGetBooking(id, {
    query: { queryKey: queryKeys.booking(id), enabled: validId, staleTime: 30_000 },
  });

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
  if (!booking) {
    return (
      <div className={styles.page} aria-busy="true" aria-label={t('loading')}>
        <Skeleton active title paragraph={{ rows: 6 }} />
      </div>
    );
  }

  const modifiable = isModifiable(booking, today);
  const status = statusKey(booking.status);

  return (
    <div className={styles.page}>
      <BackLink />
      <header className={styles.header}>
        <h1 className={styles.title}>{t('title', { number: booking.roomNumber })}</h1>
        <Tag color={STATUS_COLOURS[status]} className={styles.status}>
          {t(`status.${status}`)}
        </Tag>
      </header>

      <p aria-live="polite" className={styles.notice}>
        {notice}
      </p>

      <section aria-labelledby="details-heading" className={styles.section}>
        <h2 id="details-heading" className={styles.sectionTitle}>
          {t('details.heading')}
        </h2>
        <dl className={styles.details}>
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

      {modifiable ? (
        <>
          <EditDatesSection
            booking={booking}
            today={today}
            onSaved={() => {
              setNotice(t('edit.saved'));
            }}
            onStarted={() => {
              setNotice('');
            }}
          />
          <CancelBookingSection
            booking={booking}
            onCancelled={() => {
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
  const { session } = useAuth();
  return session?.guestId ? (
    <Link to={`/guest/${session.guestId}`} className={styles.back}>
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
