import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './shared/styles/generated/antd.css';
import './shared/styles/global.css';
import { App } from './app/App.tsx';
import { changeLanguage } from './app/providers/language.ts';
import { initialLanguage } from './i18n/index.ts';
import { cspNonce, stampKnownStyles } from './shared/lib/cspNonce.ts';

// Before any AntD component mounts (D-14).
stampKnownStyles(cspNonce());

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
  });
