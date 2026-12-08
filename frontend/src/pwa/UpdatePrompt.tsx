import { Alert, Button } from 'antd';
import { useSyncExternalStore } from 'react';
import { useTranslation } from 'react-i18next';
import styles from './Pwa.module.css';
import { pendingUpdate, subscribeUpdate } from './updates.ts';

/** F-67: "New version available - Reload" (frontend.md section 7); the new version never takes over unasked. */
export function UpdatePrompt() {
  const { t } = useTranslation();
  const apply = useSyncExternalStore(subscribeUpdate, pendingUpdate, () => null);
  if (!apply) return null;
  return (
    <Alert
      type="info"
      showIcon
      role="status"
      className={styles.banner}
      title={t('offline.updateAvailable')}
      action={
        <Button size="small" type="primary" onClick={() => void apply()}>
          {t('offline.reload')}
        </Button>
      }
    />
  );
}
