import type { ThemeConfig } from 'antd';

/**
 * AntD design tokens (ADR 0009): the single source for the runtime ConfigProvider and the build-time CSS
 * extraction (scripts/extract-antd-css.ts). `zeroRuntime` means no <style> is injected at runtime, so the
 * strict CSP of ADR 0016 holds; the extracted stylesheet carries the themed component styles.
 */
export const theme: ThemeConfig = {
  zeroRuntime: true,
  cssVar: { prefix: 'ant' },
  hashed: false,
  token: {
    // Deep teal: 4.5:1 or better against white text (WCAG 2.2 AA).
    colorPrimary: '#0b6e69',
    // AntD's default error red (#ff4d4f, about 3.3:1) and secondary text (45% black, about 3.4:1) fail 4.5:1 for
    // inline validation messages and hints; these darker values pass on white and on the layout grey.
    colorError: '#c62828',
    colorTextSecondary: 'rgba(0, 0, 0, 0.65)',
    // Typography type="secondary" uses the description colour (also 45% black by default); found by axe (F-44).
    colorTextDescription: 'rgba(0, 0, 0, 0.65)',
    borderRadius: 8,
    // 44 px touch targets on phones (R-23, frontend.md section 10).
    controlHeight: 44,
    fontSize: 16,
  },
  components: {
    Layout: { headerBg: '#0b3d3a', headerPadding: '0 16px' },
  },
};
