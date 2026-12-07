import { Tag } from 'antd';
import { useTranslation } from 'react-i18next';
import styles from './BookingStatusTag.module.css';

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

/** A booking's status as a coloured tag (booking page header, guest history rows). */
export function BookingStatusTag({ status, large = false }: { readonly status: string; readonly large?: boolean }) {
  const { t } = useTranslation('booking');
  const key = statusKey(status);
  return (
    <Tag variant="solid" color={STATUS_COLOURS[key]} className={large ? styles.large : styles.tag}>
      {t(`status.${key}`)}
    </Tag>
  );
}
