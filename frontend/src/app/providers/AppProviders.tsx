import { QueryClientProvider, type QueryClient } from '@tanstack/react-query';
import { ConfigProvider } from 'antd';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { i18n } from '../../i18n/index.ts';
import { cspNonce } from '../../shared/lib/cspNonce.ts';
import { RealtimeProvider } from '../../realtime/RealtimeProvider.tsx';
import type { OfflineStore } from '../../pwa/offlineStore.ts';
import { OfflineProvider } from '../../pwa/OfflineProvider.tsx';
import { theme } from '../theme.ts';
import { antdLocale } from './antdLocale.ts';
import { AuthProvider } from './AuthProvider.tsx';
import { GlobalErrorNotifier } from './GlobalErrorNotifier.tsx';
import { useLanguage } from './language.ts';

/** Read once: the nonce belongs to the index.html response that loaded the SPA (D-14). */
const nonce = cspNonce();

/** One place for every provider, shared by the app and the tests (frontend.md section 9). */
export function AppProviders({
  client,
  offlineStore,
  children,
}: {
  readonly client: QueryClient;
  /** F-67: where saved bookings live; IndexedDB unless a test passes its own. */
  readonly offlineStore?: OfflineStore;
  readonly children: ReactNode;
}) {
  const language = useLanguage();
  return (
    <I18nextProvider i18n={i18n}>
      <ConfigProvider
        theme={theme}
        locale={antdLocale(language)}
        direction={i18n.dir(language)}
        wave={{ disabled: true }}
        {...(nonce ? { csp: { nonce } } : {})}
      >
        <QueryClientProvider client={client}>
          <AuthProvider>
            <OfflineProvider {...(offlineStore ? { store: offlineStore } : {})}>
              <RealtimeProvider>
                <GlobalErrorNotifier />
                {children}
              </RealtimeProvider>
            </OfflineProvider>
          </AuthProvider>
        </QueryClientProvider>
      </ConfigProvider>
    </I18nextProvider>
  );
}
