import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './shared/styles/generated/antd.css';
import './shared/styles/global.css';
import { App } from './app/App.tsx';
import { changeLanguage } from './app/providers/language.ts';
import { initialLanguage } from './i18n/index.ts';
import { cspNonce, stampKnownStyles } from './shared/lib/cspNonce.ts';
import { syncOnlineFromNavigator } from './pwa/online.ts';

// Before any AntD component mounts (D-14).
stampKnownStyles(cspNonce());
// F-67: a page opened while offline starts offline (TanStack Query assumes online until an event says otherwise).
syncOnlineFromNavigator();

const container = document.getElementById('root');
if (!container) {
  throw new Error('Root element #root is missing from index.html');
}

// The saved (or browser) language is loaded before the first render, so a Hebrew visit never flashes English LTR.
void changeLanguage(initialLanguage(), { remember: false })
  .catch(() => undefined)
  .finally(() => {
    createRoot(container).render(
      <StrictMode>
        <App />
      </StrictMode>,
    );
    // F-67: the service worker (production builds only), registered after the first render and outside the
    // /search initial JS budget.
    if (import.meta.env.PROD) {
      void import('./pwa/register.ts').then(({ registerServiceWorker }) => {
        registerServiceWorker();
      });
    }
  });
