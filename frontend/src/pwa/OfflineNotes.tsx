import { Alert, Button, Empty } from 'antd';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { formatInstant } from '../shared/lib/format.ts';
import { useOnline } from './online.ts';
import { useViewer } from './context.ts';
import styles from './Pwa.module.css';

/** F-67: when the data on screen was fetched; shown only while offline. */
export function SavedAt({ updatedAt }: { readonly updatedAt: number }) {
  const { t } = useTranslation();
  const online = useOnline();
  if (online || updatedAt <= 0) return null;
  return (
    <p className={styles.savedAt}>{t('offline.savedAt', { time: formatInstant(new Date(updatedAt).toISOString()) })}</p>
  );
}

/** F-67: offline, for a page whose data this device does not have (instead of an endless skeleton). */
export function OfflineUnavailable() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const guestId = useViewer()?.guestId;
  return (
    <Empty
      className={styles.unavailable}
      description={
        <>
          <strong>{t('offline.unavailableTitle')}</strong>
          <br />
          {t('offline.unavailableBody')}
        </>
      }
    >
      {guestId && (
        <Button type="primary" onClick={() => void navigate(`/guest/${guestId}`)}>
          {t('offline.myBookings')}
        </Button>
      )}
    </Empty>
  );
}

/** F-67: in place of the edit and cancel forms while offline (mutations are disabled, T-30). */
export function ChangesUnavailable() {
  const { t } = useTranslation();
  return <Alert type="info" showIcon title={t('offline.changesUnavailable')} />;
}
