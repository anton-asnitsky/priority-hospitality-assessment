import { Alert, Button } from 'antd';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useOffline } from './context.ts';
import styles from './Pwa.module.css';

/**
 * F-67: the global offline notice under the header (frontend.md section 7). In the offline view without a session
 * it also says whose saved bookings these are and lets anyone at the device delete them (shared devices, RR-07).
 */
export function OfflineBanner() {
  const { t } = useTranslation();
  const { online, offlineOwner, forget } = useOffline();
  const [forgotten, setForgotten] = useState(false);

  if (online) return null;
  if (forgotten && !offlineOwner) {
    return <Alert type="info" showIcon role="status" title={t('offline.forgotten')} className={styles.banner} />;
  }
  return (
    <Alert
      type="warning"
      showIcon
      role="status"
      className={styles.banner}
      title={t('offline.banner')}
      description={
        <>
          <p className={styles.line}>{t('offline.bannerBody')}</p>
          {offlineOwner && <p className={styles.line}>{t('offline.savedFor', { username: offlineOwner.username })}</p>}
        </>
      }
      action={
        offlineOwner ? (
          <Button
            size="small"
            onClick={() => {
              setForgotten(true);
              void forget();
            }}
          >
            {t('offline.forget')}
          </Button>
        ) : undefined
      }
    />
  );
}
