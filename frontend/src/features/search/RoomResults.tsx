import { Alert, Button, Empty, Skeleton } from 'antd';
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
}

/** Results of the state matrix (UX): skeleton cards, empty state, banner with Retry, or room cards. */
export function RoomResults({ data, error, isPending, onRetry, access, pendingRoomId, onBook }: RoomResultsProps) {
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
        action={<Button onClick={onRetry}>{t('results.retry')}</Button>}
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
            <strong>{t('results.emptyTitle')}</strong>
            <br />
            {t('results.emptyHint')}
          </>
        }
      />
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
                disabled={pendingRoomId !== null && pendingRoomId !== room.roomId}
                aria-label={
                  access === 'signIn'
                    ? t('room.signInToBookLabel', { number: room.roomNumber })
                    : t('room.bookLabel', { number: room.roomNumber })
                }
                onClick={() => {
                  onBook(room);
                }}
              >
                {access === 'signIn' ? t('room.signInToBook') : t('room.book')}
              </Button>
            )}
          </li>
        );
      })}
    </ul>
  );
}
