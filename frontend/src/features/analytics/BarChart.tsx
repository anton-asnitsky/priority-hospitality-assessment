import styles from './BarChart.module.css';

export interface BarSeries {
  readonly key: string;
  readonly label: string;
  /** One value per category, in the same order as `categories`. */
  readonly values: readonly number[];
  /** Colour role from the AntD theme tokens (classes in BarChart.module.css, so no inline style meets the CSP). */
  readonly tone: 'primary' | 'error' | 'success';
}

interface BarChartProps {
  /** Short description for assistive technology; the table next to the chart carries the numbers. */
  readonly label: string;
  readonly categories: readonly string[];
  readonly series: readonly BarSeries[];
  /** Upper bound of the value axis; the largest value when omitted. */
  readonly max?: number;
  /** Shown under a category every `tickEvery` bars, so long ranges stay readable. */
  readonly tickLabel: (category: string) => string;
}

const HEIGHT = 160;
const AXIS = 20;

/**
 * Plain SVG bars (no chart library: no new dependency or bundle cost, and nothing that injects `<style>` past the CSP).
 * Decorative for screen readers (`role="img"` + label); every chart on the page has a data table with the same values.
 * Time runs left to right in both languages, like the dates in the table.
 */
export function BarChart({ label, categories, series, max, tickLabel }: BarChartProps) {
  const top = Math.max(max ?? 0, ...series.flatMap((s) => s.values), 1);
  const slot = 100 / Math.max(categories.length, 1);
  const barWidth = (slot * 0.8) / Math.max(series.length, 1);
  const tickEvery = Math.max(1, Math.ceil(categories.length / 8));

  return (
    <div className={styles.chart} dir="ltr">
      <svg role="img" aria-label={label} viewBox={`0 0 100 ${String(HEIGHT + AXIS)}`} preserveAspectRatio="none">
        <line x1={0} x2={100} y1={HEIGHT} y2={HEIGHT} className={styles.axis} vectorEffect="non-scaling-stroke" />
        {categories.map((category, i) =>
          series.map((s, j) => {
            const value = s.values[i] ?? 0;
            const height = (value / top) * HEIGHT;
            return (
              <rect
                key={`${category}-${s.key}`}
                data-testid={`bar-${s.key}`}
                x={i * slot + slot * 0.1 + j * barWidth}
                y={HEIGHT - height}
                width={barWidth}
                height={height}
                className={styles[s.tone]}
              />
            );
          }),
        )}
      </svg>
      <div className={styles.ticks} aria-hidden="true">
        {categories.map((category, i) => (
          <span key={category} className={styles.tick}>
            {i % tickEvery === 0 ? tickLabel(category) : ''}
          </span>
        ))}
      </div>
      {series.length > 1 && (
        <ul className={styles.legend} aria-hidden="true">
          {series.map((s) => (
            <li key={s.key}>
              <svg viewBox="0 0 10 10" className={styles.swatch}>
                <rect width={10} height={10} className={styles[s.tone]} />
              </svg>
              {s.label}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
