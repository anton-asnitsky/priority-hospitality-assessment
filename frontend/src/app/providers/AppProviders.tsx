import { QueryClientProvider, type QueryClient } from '@tanstack/react-query';
import { ConfigProvider } from 'antd';
import enUS from 'antd/locale/en_US';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { i18n } from '../../i18n/index.ts';
import { cspNonce } from '../../shared/lib/cspNonce.ts';
import { theme } from '../theme.ts';
import { AuthProvider } from './AuthProvider.tsx';
import { GlobalErrorNotifier } from './GlobalErrorNotifier.tsx';

/** Read once: the nonce belongs to the index.html response that loaded the SPA (D-14). */
const nonce = cspNonce();

/** One place for every provider, shared by the app and the tests (frontend.md section 9). */
export function AppProviders({ client, children }: { readonly client: QueryClient; readonly children: ReactNode }) {
  return (
    <I18nextProvider i18n={i18n}>
      <ConfigProvider theme={theme} locale={enUS} wave={{ disabled: true }} {...(nonce ? { csp: { nonce } } : {})}>
        <QueryClientProvider client={client}>
          <AuthProvider>
            <GlobalErrorNotifier />
            {children}
          </AuthProvider>
        </QueryClientProvider>
      </ConfigProvider>
    </I18nextProvider>
  );
}
