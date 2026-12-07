import { useQueryClient } from '@tanstack/react-query';
import { Alert } from 'antd';
import { useTranslation } from 'react-i18next';
import { useUpdateBooking } from '../../api/generated/bookings/bookings.ts';
import type { Booking } from '../../api/generated/model/index.ts';
import { fieldErrorCodes } from '../../api/problem.ts';
import { queryKeys } from '../../api/queryKeys.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { StayDatesForm } from '../../shared/ui/StayDatesForm.tsx';
import styles from './BookingPage.module.css';

interface EditDatesSectionProps {
  readonly booking: Booking;
  readonly today: string;
  readonly onStarted: () => void;
  readonly onSaved: () => void;
}

/** Codes after which the booking on screen is stale: reload it so the page shows what the server has. */
const RELOAD_CODES = new Set(['concurrency_conflict', 'booking_not_modifiable', 'booking_not_found']);

/**
 * **Edit dates** for the same room (PUT is a full replacement; the room does not change here). A 409 says why
 * inline: the room is taken for the new dates, or the booking changed or closed meanwhile (then it is reloaded).
 */
export function EditDatesSection({ booking, today, onStarted, onSaved }: EditDatesSectionProps) {
  const { t } = useTranslation('booking');
  const client = useQueryClient();
  const update = useUpdateBooking({
    mutation: {
      onSuccess: (updated) => {
        client.setQueryData(queryKeys.booking(updated.id), updated);
        void client.invalidateQueries({ queryKey: queryKeys.availability() });
        void client.invalidateQueries({ queryKey: queryKeys.guestBookings(updated.guestId) });
        onSaved();
      },
      onError: (error) => {
        if (RELOAD_CODES.has(error.code)) void client.invalidateQueries({ queryKey: queryKeys.booking(booking.id) });
      },
    },
  });

  const error = update.isError && !update.error.isTransient ? update.error : null;
  const serverErrors = error?.status === 400 ? fieldErrorCodes(error) : undefined;

  return (
    <section aria-labelledby="edit-heading" className={styles.section}>
      <h2 id="edit-heading" className={styles.sectionTitle}>
        {t('edit.heading')}
      </h2>
      <p className={styles.intro}>{t('edit.intro')}</p>
      {error && error.status !== 400 && (
        <Alert type="error" showIcon role="alert" title={errorMessage(error)} className={styles.alert} />
      )}
      <StayDatesForm
        // Starts again from the saved dates after every successful change.
        key={`${booking.checkIn}|${booking.checkOut}`}
        idPrefix="edit"
        ariaLabel={t('edit.heading')}
        today={today}
        initial={{ checkIn: booking.checkIn, checkOut: booking.checkOut }}
        requireChange
        {...(serverErrors ? { serverErrors } : {})}
        pending={update.isPending}
        submitLabel={t('edit.submit')}
        onSubmit={(dates) => {
          onStarted();
          update.mutate({
            id: booking.id,
            data: { roomId: booking.roomId, checkIn: dates.checkIn, checkOut: dates.checkOut },
          });
        }}
      />
    </section>
  );
}
