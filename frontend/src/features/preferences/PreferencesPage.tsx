import { Alert, Button, Result, Skeleton } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { errorMessage } from '../../shared/lib/errors.ts';
import { isUuid } from '../../shared/lib/ids.ts';
import { useAuth } from '../auth/session.ts';
import { OfflineUnavailable } from '../../pwa/OfflineNotes.tsx';
import { useOnline } from '../../pwa/online.ts';
import { PreferencesForm } from './PreferencesForm.tsx';
import { PreferencesSummary } from './PreferencesSummary.tsx';
import styles from './Preferences.module.css';
import { usePreferences } from './usePreferences.ts';

/**
 * `/guest/:id/preferences` (F-70, B-08): the guest edits their own room and dietary preferences; Staff and Admins
 * see them read-only. The API decides who may read (403 for anyone else, and for Staff without a booking).
 */
export function PreferencesPage() {
  const { id = '' } = useParams();
  const validId = isUuid(id);
  const { t } = useTranslation('preferences');
  const { session } = useAuth();
  const online = useOnline();
  const query = usePreferences(id, validId);
  const isOwner = session?.role === 'Guest' && session.guestId === id;

  if (!validId || query.error?.status === 404) return <PreferencesProblem kind="notFound" />;
  if (query.error?.status === 403) return <PreferencesProblem kind="forbidden" />;

  const header = (
    <>
      <Link to={`/guest/${id}`} className={styles.back}>
        {t('back')}
      </Link>
      <header>
        <h1 className={styles.title}>{isOwner ? t('titleOwn') : t('titleStaff')}</h1>
        <p className={styles.intro}>{isOwner ? t('intro') : t('introStaff')}</p>
        {!isOwner && (
          <p className={styles.intro}>
            {t('guestId')} <bdi dir="ltr">{id}</bdi>
          </p>
        )}
      </header>
    </>
  );

  if (query.error && !query.data) {
    return (
      <div className={styles.page}>
        {header}
        <Alert
          type="error"
          showIcon
          role="alert"
          title={`${t('loadFailed')} ${errorMessage(query.error)}`}
          description={t('supportId', { ns: 'common', id: query.error.correlationId })}
          action={<Button onClick={() => void query.refetch()}>{t('retry')}</Button>}
        />
      </div>
    );
  }

  if (!query.data) {
    return (
      <div className={styles.page}>
        {header}
        {online ? (
          <div role="status" aria-busy="true" aria-label={t('loading')} className={styles.section}>
            <Skeleton active title={false} paragraph={{ rows: 4 }} />
          </div>
        ) : (
          // F-67: preferences are never kept on the device (T-20).
          <OfflineUnavailable />
        )}
      </div>
    );
  }

  return (
    <div className={styles.page}>
      {header}
      {isOwner ? (
        // Starts from what is stored; the form keeps its own state while the guest edits and saves.
        <PreferencesForm key={id} guestId={id} preferences={query.data} />
      ) : (
        <section className={styles.section}>
          <PreferencesSummary preferences={query.data} />
        </section>
      )}
    </div>
  );
}

function PreferencesProblem({ kind }: { readonly kind: 'notFound' | 'forbidden' }) {
  const { t } = useTranslation('preferences');
  const navigate = useNavigate();
  return (
    <Result
      status={kind === 'notFound' ? '404' : '403'}
      title={<h1 className={styles.problemTitle}>{t(`${kind}.title`)}</h1>}
      subTitle={t(`${kind}.body`)}
      extra={
        <Button type="primary" onClick={() => void navigate('/search')}>
          {t('searchCta', { ns: 'guest' })}
        </Button>
      }
    />
  );
}
