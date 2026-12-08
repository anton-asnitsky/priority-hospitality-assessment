import { Badge } from 'antd';
import { useTranslation } from 'react-i18next';
import { useOnline } from '../pwa/online.ts';
import type { LiveState } from './connection.ts';
import { useRealtime } from './context.ts';
import styles from './LiveStatus.module.css';

const BADGE = {
  connecting: 'processing',
  connected: 'success',
  reconnecting: 'warning',
  // Not the pale default dot: paused is worth noticing (and the dot keeps 3:1 against the page).
  disconnected: 'error',
} as const satisfies Record<LiveState, 'processing' | 'success' | 'warning' | 'error'>;

/**
 * The small connection indicator of the booking and guest pages (frontend.md section 6). Not a live region: the state
 * changes on every page load, and screen readers hear about real booking changes from the page's own notice instead.
 */
export function LiveStatus() {
  const { state } = useRealtime();
  const { t } = useTranslation();
  const online = useOnline();
  // F-67: offline, the offline banner says it all; "retrying" would only add noise.
  if (!state || !online) return null;
  return (
    <span className={styles.status} data-state={state}>
      <Badge status={BADGE[state]} text={t(`live.${state}`)} />
    </span>
  );
}
