import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { extractStyle } from '@ant-design/static-style-extract';
import { ConfigProvider } from 'antd';
import { createElement, type ReactNode } from 'react';
import { theme } from '../src/app/theme.ts';

// Build-time CSS for AntD's zero-runtime mode (ADR 0009, frontend.md section 1): themed component styles are
// written to a stylesheet that main.tsx imports, so nothing injects <style> at runtime (CSP, ADR 0016).
const root = dirname(dirname(fileURLToPath(import.meta.url)));
const target = resolve(root, 'src/shared/styles/generated/antd.css');

// Only the components the SPA uses, to stay inside the 50 kB (gzip) CSS budget (frontend.md section 10).
// Add a component here when a page starts using it; a missing entry shows up as an unstyled component.
const usedComponents = [
  'Alert',
  'App',
  'Button',
  'Card',
  'Empty',
  'Form',
  'Row',
  'Col',
  'Input',
  'Layout',
  'Modal',
  'message',
  'notification',
  'Result',
  'Skeleton',
  'Space',
  'Flex',
  'Spin',
  'Tabs',
  'Tag',
  'Typography',
];

const css = extractStyle({
  includes: usedComponents,
  customTheme: (node: ReactNode) => createElement(ConfigProvider, { theme: { ...theme, zeroRuntime: false } }, node),
});
mkdirSync(dirname(target), { recursive: true });
writeFileSync(target, css);
console.log(`AntD CSS: ${String(Math.round(css.length / 1024))} kB -> ${target}`);
