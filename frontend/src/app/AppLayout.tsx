import { Alert, Button, Flex, Layout, Spin } from 'antd';
import { Suspense } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet } from 'react-router';
import { useAuth } from '../features/auth/session.ts';
import styles from './AppLayout.module.css';
import { LanguageSwitch } from './LanguageSwitch.tsx';
import { useViewer } from '../pwa/context.ts';
import { OfflineBanner } from '../pwa/OfflineBanner.tsx';
import { UpdatePrompt } from '../pwa/UpdatePrompt.tsx';

/** Mobile-first shell (R-23): brand, navigation and session controls wrap on narrow screens. */
export function AppLayout() {
  const { t } = useTranslation();
  const { session, endReason, signOut } = useAuth();
  // F-67: offline without a session, the owner of the saved bookings still gets a link to them.
  const viewer = useViewer();

  return (
    <Layout className={styles.layout}>
      <Layout.Header className={styles.header}>
        <Flex align="center" justify="space-between" wrap gap="small" className={styles.bar}>
          <Link to="/search" className={styles.brand}>
            {t('brand')}
          </Link>
          <nav aria-label={t('brand')}>
            <Flex align="center" wrap gap="middle">
              <NavLink to="/search" className={styles.link}>
                {t('nav.search')}
              </NavLink>
              {viewer?.role === 'Guest' && (
                <NavLink to="/me" className={styles.link}>
                  {t('nav.myBookings')}
                </NavLink>
              )}
              {(session?.role === 'Staff' || session?.role === 'Admin') && (
                <NavLink to="/analytics" className={styles.link}>
                  {t('nav.analytics')}
                </NavLink>
              )}
              {session ? (
                <>
                  <span className={styles.user}>{t('nav.signedInAs', { username: session.username })}</span>
                  <Button
                    onClick={() => {
                      signOut();
                    }}
                  >
                    {t('nav.signOut')}
                  </Button>
                </>
              ) : (
                <NavLink to="/login" className={styles.link}>
                  {t('nav.signIn')}
                </NavLink>
              )}
              <LanguageSwitch />
            </Flex>
          </nav>
        </Flex>
      </Layout.Header>
      <Layout.Content className={styles.content}>
        <main>
          <UpdatePrompt />
          <OfflineBanner />
          {/* F-62: after an erasure, until someone signs in again. */}
          {!session && endReason === 'erased' && (
            <Alert type="success" showIcon role="status" title={t('dataErased')} className={styles.notice} />
          )}
          <Suspense fallback={<Spin aria-label={t('loading')} />}>
            <Outlet />
          </Suspense>
        </main>
      </Layout.Content>
    </Layout>
  );
}
