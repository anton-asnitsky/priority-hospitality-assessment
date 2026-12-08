import { Alert, Button, Empty, Skeleton } from 'antd';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { AvailabilityResponse, AvailableRoom } from '../../api/generated/model/index.ts';
import type { ApiError } from '../../api/problem.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { formatMoney, roomTypeLabel } from '../../shared/lib/format.ts';
import styles from './SearchPage.module.css';
import type { BookAccess } from './useBookRoom.ts';

interface RoomResultsProps {
  readonly data: AvailabilityResponse | undefined;
  readonly error: ApiError | null;
  readonly isPending: boolean;
  readonly onRetry: () => void;
  readonly access: BookAccess;
  readonly pendingRoomId: number | null;
  readonly onBook: (room: AvailableRoom) => void;
  /** F-61: whether filters narrowed the result, so the empty state offers to clear them. */
  readonly filtered?: boolean;
  readonly onClearFilters?: () => void;
  /** F-67: offline, results already loaded stay visible but cannot be booked. */
  readonly offline?: boolean;
}

/** Results of the state matrix (UX): skeleton cards, empty state, banner with Retry, or room cards. */
export function RoomResults({
  data,
  error,
  isPending,
  onRetry,
  access,
  pendingRoomId,
  onBook,
  filtered = false,
  onClearFilters,
  offline = false,
}: RoomResultsProps) {
  const { t } = useTranslation('search');

  if (error) {
    // 400 is shown on the form fields; anything else gets a banner with Retry.
    if (error.status === 400) return null;
    const message =
      error.code === 'rate_limited'
        ? error.retryAfterSeconds !== undefined
          ? t('results.rateLimited', { seconds: error.retryAfterSeconds })
          : t('results.rateLimitedNoWait')
        : `${t('results.error')} ${errorMessage(error)}`;
    return (
      <Alert
        type="error"
        showIcon
        role="alert"
        title={message}
        description={t('supportId', { ns: 'common', id: error.correlationId })}
        action={
          error.code === 'rate_limited' && error.retryAfterSeconds !== undefined ? (
            <RetryCountdown key={error.correlationId} seconds={error.retryAfterSeconds} onRetry={onRetry} />
          ) : (
            <Button onClick={onRetry}>{t('results.retry')}</Button>
          )
        }
      />
    );
  }

  if (isPending || !data) {
    return (
      <div className={styles.grid} aria-busy="true" aria-label={t('results.loading')}>
        {[0, 1, 2].map((key) => (
          <div key={key} className={styles.card}>
            <Skeleton active title paragraph={{ rows: 2 }} />
          </div>
        ))}
      </div>
    );
  }

  if (data.rooms.length === 0) {
    return (
      <Empty
        className={styles.empty}
        description={
          <>
            <strong>{t(filtered ? 'results.emptyFilteredTitle' : 'results.emptyTitle')}</strong>
            <br />
            {t(filtered ? 'results.emptyFilteredHint' : 'results.emptyHint')}
          </>
        }
      >
        {filtered && onClearFilters && <Button onClick={onClearFilters}>{t('filters.clear')}</Button>}
      </Empty>
    );
  }

  return (
    <ul className={styles.grid}>
      {data.rooms.map((room) => {
        const label = t('room.title', { number: room.roomNumber });
        return (
          <li key={room.roomId} className={styles.card}>
            <h3 className={styles.roomTitle}>{label}</h3>
            <p className={styles.roomType}>{roomTypeLabel(room.roomType)}</p>
            <p className={styles.price}>
              <strong>
                {t('room.total', { price: formatMoney(room.totalPrice, data.currency), count: data.nights })}
              </strong>
              <br />
              <span className={styles.perNight}>
                {t('room.perNight', { price: formatMoney(room.nightlyRate, data.currency) })}
              </span>
            </p>
            {access !== 'notGuest' && (
              <Button
                type="primary"
                block
                loading={pendingRoomId === room.roomId}
                disabled={offline || (pendingRoomId !== null && pendingRoomId !== room.roomId)}
                aria-label={
                  offline
                    ? t('offline.bookUnavailableLabel', { ns: 'common', number: room.roomNumber })
                    : access === 'signIn'
                      ? t('room.signInToBookLabel', { number: room.roomNumber })
                      : t('room.bookLabel', { number: room.roomNumber })
                }
                onClick={() => {
                  onBook(room);
                }}
              >
                {offline
                  ? t('offline.unavailable', { ns: 'common' })
                  : access === 'signIn'
                    ? t('room.signInToBook')
                    : t('room.book')}
              </Button>
            )}
          </li>
        );
      })}
    </ul>
  );
}

/**
 * Retry after a 429 (ADR 0016): disabled until `Retry-After` has passed, counting down in its label, so a retry
 * cannot be rejected again. The banner text stays still, so screen readers announce it once.
 */
function RetryCountdown({ seconds, onRetry }: { readonly seconds: number; readonly onRetry: () => void }) {
  const { t } = useTranslation('search');
  const [left, setLeft] = useState(seconds);

  useEffect(() => {
    if (left <= 0) return undefined;
    const timer = window.setTimeout(() => {
      setLeft((value) => value - 1);
    }, 1000);
    return () => {
      window.clearTimeout(timer);
    };
  }, [left]);

  return (
    <Button onClick={onRetry} disabled={left > 0}>
      {left > 0 ? t('results.retryIn', { seconds: left }) : t('results.retry')}
    </Button>
  );
}
