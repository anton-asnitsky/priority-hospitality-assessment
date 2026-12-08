import { Button } from 'antd';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { isUuid } from '../../shared/lib/ids.ts';
import { PreferencesSummary } from './PreferencesSummary.tsx';
import styles from './Preferences.module.css';
import { usePreferences } from './usePreferences.ts';

/**
 * F-70: the guest's preferences on a booking, for Staff and Admins ("shown to staff on the booking"). Hidden when the
 * API refuses (403: Staff and a guest without a current or recent stay) or the guest is unknown (404), so the booking
 * page stays usable either way; other failures offer Retry.
 */
export function GuestPreferencesCard({ guestId }: { readonly guestId: string }) {
  const { t } = useTranslation('preferences');
  const headingId = useId();
  const valid = isUuid(guestId);
  const query = usePreferences(guestId, valid);

  if (!valid || query.error?.status === 403 || query.error?.status === 404) return null;

  return (
    <section aria-labelledby={headingId} className={styles.section} aria-busy={query.isPending}>
      <h2 id={headingId} className={styles.sectionTitle}>
        {t('summary.heading')}
      </h2>
      {query.data ? (
        <PreferencesSummary preferences={query.data} />
      ) : query.error ? (
        <div className={styles.actions}>
          <p className={styles.intro}>{t('loadFailed')}</p>
          <Button onClick={() => void query.refetch()}>{t('retry')}</Button>
        </div>
      ) : (
        <p className={styles.intro}>{t('loading')}</p>
      )}
      <Link to={`/guest/${guestId}/preferences`} className={styles.back}>
        {t('link')}
      </Link>
    </section>
  );
}
