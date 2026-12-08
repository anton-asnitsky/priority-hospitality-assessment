import { useQuery } from '@tanstack/react-query';
import { Alert, Button, Card, Flex, Result, Skeleton, Statistic } from 'antd';
import { useMemo } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { getBookingTrend, getOccupancy, getRevenue } from '../../api/generated-analytics/analytics.ts';
import type { ApiError } from '../../api/problem.ts';
import { i18n } from '../../i18n/index.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { formatMoney, formatStayDate, roomTypeLabel } from '../../shared/lib/format.ts';
import { hotelToday } from '../../shared/lib/hotelTime.ts';
import { DateField } from '../../shared/ui/DateField.tsx';
import styles from './AnalyticsPage.module.css';
import { BarChart } from './BarChart.tsx';
import { MAX_RANGE_DAYS, PRESETS, presetRange, rangeFromSearch, rangeProblem, type DayRange } from './range.ts';

/** Figures change with every booking event; a minute keeps a dashboard left open fresh without hammering the API. */
const REFRESH_MS = 60_000;

const analyticsKeys = {
  report: (name: string, range: DayRange) => ['analytics', name, range.from, range.to] as const,
};

/**
 * `/analytics` (F-68, B-15): the Staff/Admin dashboard. Occupancy per night, bookings and cancellations per day and
 * revenue by room type for a date range kept in the URL (`?from&to`, shareable). Data comes from analytics-api through
 * the gateway (full mode); the API decides who may read which hotel, the route only hides the page from guests.
 */
export function AnalyticsPage() {
  const { t } = useTranslation('analytics');
  const today = useMemo(() => hotelToday(), []);
  const [params, setParams] = useSearchParams();
  const range = useMemo(() => rangeFromSearch(params, today), [params, today]);

  const occupancy = useQuery({
    queryKey: analyticsKeys.report('occupancy', range),
    queryFn: ({ signal }) => getOccupancy(range, { signal }),
    refetchInterval: REFRESH_MS,
  });
  const trend = useQuery({
    queryKey: analyticsKeys.report('trend', range),
    queryFn: ({ signal }) => getBookingTrend(range, { signal }),
    refetchInterval: REFRESH_MS,
  });
  const revenue = useQuery({
    queryKey: analyticsKeys.report('revenue', range),
    queryFn: ({ signal }) => getRevenue(range, { signal }),
    refetchInterval: REFRESH_MS,
  });

  const show = (next: DayRange) => {
    setParams({ from: next.from, to: next.to });
  };

  const failure = [occupancy.error, trend.error, revenue.error].find((e): e is ApiError => Boolean(e));
  if (failure?.status === 403) {
    return <Result status="403" title={t('forbidden.title')} subTitle={t('forbidden.body')} />;
  }

  const unavailable = failure && (failure.status === 404 || failure.status === 502 || failure.status === 503);
  const revenueTotals = totalsByCurrency(revenue.data?.lines ?? []);

  return (
    <div className={styles.page}>
      <header className={styles.header}>
        <h1 className={styles.title}>{t('title')}</h1>
        <p className={styles.subtitle}>{t('subtitle')}</p>
      </header>

      <RangeForm range={range} today={today} onSubmit={show} />

      {failure && (
        <Alert
          type={unavailable ? 'warning' : 'error'}
          showIcon
          role="alert"
          title={unavailable ? t('unavailable.title') : errorMessage(failure)}
          description={unavailable ? t('unavailable.body') : undefined}
        />
      )}

      <section aria-labelledby="analytics-summary" className={styles.kpis}>
        <h2 id="analytics-summary" className={styles.visuallyHidden}>
          {t('summary')}
        </h2>
        <Card size="small">
          <Statistic
            title={t('kpi.occupancy')}
            loading={occupancy.isPending}
            value={occupancy.data ? formatPercent(occupancy.data.averagePercent) : '-'}
          />
        </Card>
        <Card size="small">
          <Statistic title={t('kpi.created')} loading={trend.isPending} value={trend.data?.totalCreated ?? '-'} />
        </Card>
        <Card size="small">
          <Statistic title={t('kpi.cancelled')} loading={trend.isPending} value={trend.data?.totalCancelled ?? '-'} />
        </Card>
        <Card size="small">
          <Statistic
            title={t('kpi.revenue')}
            loading={revenue.isPending}
            value={revenueTotals.length > 0 ? revenueTotals.map(([c, a]) => formatMoney(a, c)).join(' · ') : '-'}
          />
        </Card>
      </section>

      <Card title={<h2 className={styles.cardTitle}>{t('occupancy.title')}</h2>}>
        {occupancy.data ? (
          <>
            <BarChart
              label={t('occupancy.chart', { average: formatPercent(occupancy.data.averagePercent) })}
              categories={occupancy.data.days.map((d) => d.date)}
              series={[
                {
                  key: 'occupancy',
                  label: t('occupancy.percent'),
                  values: occupancy.data.days.map((d) => d.percent),
                  tone: 'primary',
                },
              ]}
              max={100}
              tickLabel={shortDate}
            />
            <DataTable
              caption={t('occupancy.table')}
              headers={[t('table.date'), t('occupancy.sold'), t('occupancy.available'), t('occupancy.percent')]}
              rows={occupancy.data.days.map((d) => [
                formatStayDate(d.date),
                String(d.roomsSold),
                String(d.roomsAvailable),
                formatPercent(d.percent),
              ])}
            />
          </>
        ) : (
          <Skeleton active={occupancy.isPending} paragraph={{ rows: 4 }} />
        )}
      </Card>

      <Card title={<h2 className={styles.cardTitle}>{t('trend.title')}</h2>}>
        {trend.data ? (
          <>
            <BarChart
              label={t('trend.chart', { created: trend.data.totalCreated, cancelled: trend.data.totalCancelled })}
              categories={trend.data.days.map((d) => d.date)}
              series={[
                {
                  key: 'created',
                  label: t('trend.created'),
                  values: trend.data.days.map((d) => d.created),
                  tone: 'success',
                },
                {
                  key: 'cancelled',
                  label: t('trend.cancelled'),
                  values: trend.data.days.map((d) => d.cancelled),
                  tone: 'error',
                },
              ]}
              tickLabel={shortDate}
            />
            <DataTable
              caption={t('trend.table')}
              headers={[t('table.date'), t('trend.created'), t('trend.cancelled')]}
              rows={trend.data.days.map((d) => [formatStayDate(d.date), String(d.created), String(d.cancelled)])}
            />
          </>
        ) : (
          <Skeleton active={trend.isPending} paragraph={{ rows: 4 }} />
        )}
      </Card>

      <Card title={<h2 className={styles.cardTitle}>{t('revenue.title')}</h2>}>
        {revenue.data ? (
          <>
            <BarChart
              label={t('revenue.chart')}
              categories={revenue.data.lines.map((l) => `${l.roomType}-${l.currency}`)}
              series={[
                {
                  key: 'revenue',
                  label: t('revenue.amount'),
                  values: revenue.data.lines.map((l) => l.revenue),
                  tone: 'primary',
                },
              ]}
              tickLabel={(category) => roomTypeLabel(category.split('-')[0] ?? '')}
            />
            <DataTable
              caption={t('revenue.table')}
              headers={[t('revenue.roomType'), t('revenue.nights'), t('revenue.amount')]}
              rows={revenue.data.lines.map((l) => [
                roomTypeLabel(l.roomType),
                String(l.nights),
                formatMoney(l.revenue, l.currency),
              ])}
            />
          </>
        ) : (
          <Skeleton active={revenue.isPending} paragraph={{ rows: 3 }} />
        )}
      </Card>
    </div>
  );
}

interface RangeValues {
  from: string;
  to: string;
}

function RangeForm({
  range,
  today,
  onSubmit,
}: {
  range: DayRange;
  today: string;
  onSubmit: (range: DayRange) => void;
}) {
  const { t } = useTranslation('analytics');
  const { register, handleSubmit, setError, reset, formState } = useForm<RangeValues>({ values: { ...range } });

  const submit = handleSubmit((values) => {
    const problem = rangeProblem(values);
    if (problem) {
      setError('to', { message: t(`range.${problem}`, { days: MAX_RANGE_DAYS }) });
      return;
    }
    onSubmit(values);
  });

  return (
    <form className={styles.range} onSubmit={(event) => void submit(event)} aria-label={t('range.label')} noValidate>
      <Flex wrap gap="middle" align="end">
        <DateField id="analytics-from" label={t('range.from')} registration={register('from')} />
        <DateField
          id="analytics-to"
          label={t('range.to')}
          error={formState.errors.to?.message}
          registration={register('to')}
        />
        <Button type="primary" htmlType="submit">
          {t('range.show')}
        </Button>
      </Flex>
      <Flex wrap gap="small">
        {PRESETS.map((preset) => (
          <Button
            key={preset}
            size="small"
            onClick={() => {
              const next = presetRange(preset, today);
              reset(next);
              onSubmit(next);
            }}
          >
            {t(`range.presets.${preset}`)}
          </Button>
        ))}
      </Flex>
    </form>
  );
}

/** The numbers behind a chart, for screen readers and keyboard users; collapsed so the page stays short. */
function DataTable({ caption, headers, rows }: { caption: string; headers: string[]; rows: string[][] }) {
  return (
    <details className={styles.details}>
      <summary>{caption}</summary>
      <div className={styles.tableWrap}>
        <table className={styles.table}>
          <caption className={styles.visuallyHidden}>{caption}</caption>
          <thead>
            <tr>
              {headers.map((header) => (
                <th key={header} scope="col">
                  {header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row[0]}>
                {row.map((cell, i) =>
                  i === 0 ? (
                    <th key={i} scope="row">
                      {cell}
                    </th>
                  ) : (
                    <td key={i}>{cell}</td>
                  ),
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </details>
  );
}

function formatPercent(value: number): string {
  return `${new Intl.NumberFormat(i18n.language, { maximumFractionDigits: 1 }).format(value)}%`;
}

function shortDate(date: string): string {
  return date.slice(5).replace('-', '/');
}

/** Revenue per currency (one line per room type and currency from the API). */
function totalsByCurrency(lines: readonly { currency: string; revenue: number }[]): [string, number][] {
  const totals = new Map<string, number>();
  for (const line of lines) totals.set(line.currency, (totals.get(line.currency) ?? 0) + line.revenue);
  return [...totals.entries()].map(([currency, amount]) => [currency, Math.round(amount * 100) / 100]);
}
