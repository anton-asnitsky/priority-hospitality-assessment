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
    borderRadius: 8,
    // 44 px touch targets on phones (R-23, frontend.md section 10).
    controlHeight: 44,
    fontSize: 16,
  },
  components: {
    Layout: { headerBg: '#0b3d3a', headerPadding: '0 16px' },
  },
};
