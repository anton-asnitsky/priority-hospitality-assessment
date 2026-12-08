import { useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Modal } from 'antd';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCancelBooking } from '../../api/generated/bookings/bookings.ts';
import type { Booking } from '../../api/generated/model/index.ts';
import { queryKeys } from '../../api/queryKeys.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { formatStayDate } from '../../shared/lib/format.ts';
import styles from './BookingPage.module.css';

interface CancelBookingSectionProps {
  readonly booking: Booking;
  readonly onCancelled: () => void;
  /** Called when the guest confirms, before the request (F-66: the push about it is this page's own change). */
  readonly onStarted?: () => void;
}

/** **Cancel booking** behind a confirmation dialog; DELETE answers 204, so the booking is reloaded afterwards. */
export function CancelBookingSection({ booking, onCancelled, onStarted }: CancelBookingSectionProps) {
  const { t } = useTranslation('booking');
  const client = useQueryClient();
  const [confirming, setConfirming] = useState(false);

  const cancel = useCancelBooking({
    mutation: {
      onSuccess: () => {
        setConfirming(false);
        void client.invalidateQueries({ queryKey: queryKeys.booking(booking.id) });
        void client.invalidateQueries({ queryKey: queryKeys.availability() });
        void client.invalidateQueries({ queryKey: queryKeys.guestBookings(booking.guestId) });
        onCancelled();
      },
      onError: (error) => {
        setConfirming(false);
        if (error.code === 'booking_not_modifiable') {
          void client.invalidateQueries({ queryKey: queryKeys.booking(booking.id) });
        }
      },
    },
  });

  const error = cancel.isError && !cancel.error.isTransient ? cancel.error : null;

  return (
    <section aria-labelledby="cancel-heading" className={styles.section}>
      <h2 id="cancel-heading" className={styles.sectionTitle}>
        {t('cancel.heading')}
      </h2>
      <p className={styles.intro}>{t('cancel.intro')}</p>
      {error && <Alert type="error" showIcon role="alert" title={errorMessage(error)} className={styles.alert} />}
      <Button
        danger
        className={styles.cancelButton}
        onClick={() => {
          cancel.reset();
          setConfirming(true);
        }}
      >
        {t('cancel.button')}
      </Button>
      <Modal
        open={confirming}
        title={t('cancel.confirmTitle')}
        okText={t('cancel.confirm')}
        cancelText={t('cancel.keep')}
        okButtonProps={{ danger: true }}
        confirmLoading={cancel.isPending}
        onOk={() => {
          onStarted?.();
          cancel.mutate({ id: booking.id });
        }}
        onCancel={() => {
          if (!cancel.isPending) setConfirming(false);
        }}
      >
        <p>
          {t('cancel.confirmBody', {
            number: booking.roomNumber,
            from: formatStayDate(booking.checkIn),
            to: formatStayDate(booking.checkOut),
          })}
        </p>
      </Modal>
    </section>
  );
}
