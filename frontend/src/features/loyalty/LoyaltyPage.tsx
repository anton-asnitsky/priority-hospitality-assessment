import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Alert, Button, Card, Grid, Pagination, Progress, Result, Skeleton, Tag } from 'antd';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { getLoyaltyLedger, getLoyaltyMember, getLoyaltyTiers } from '../../api/generated-loyalty/loyalty.ts';
import type { LedgerEntry, LoyaltyMember, Tier } from '../../api/generated-loyalty/model/index.ts';
import type { ApiError } from '../../api/problem.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { formatInstant, formatStayDate } from '../../shared/lib/format.ts';
import { isUuid } from '../../shared/lib/ids.ts';
import { useAuth } from '../auth/session.ts';
import styles from './LoyaltyPage.module.css';

const PAGE_SIZE = 20;

const loyaltyKeys = {
  tiers: ['loyalty', 'tiers'] as const,
  member: (guestId: string) => ['loyalty', 'member', guestId] as const,
  ledger: (guestId: string, page: number) => ['loyalty', 'ledger', guestId, page] as const,
};

/** loyalty-api's 404 for an erased member; any other 404 means the service is not deployed (core mode). */
const MEMBER_ERASED = 'member_erased';

/** loyalty-api is not deployed (core mode sends /api/loyalty to booking-api, which answers 404) or not reachable. */
function isUnavailable(error: ApiError | null | undefined): boolean {
  if (!error) return false;
  if (error.status === 404) return error.code !== MEMBER_ERASED;
  return error.status === 502 || error.status === 503;
}

/**
 * `/guest/:id/loyalty` (F-71): the guest's tier, posted and pending points, progress to the next tier, the tier
 * benefits and the points ledger. The owner guest and staff can open it; loyalty-api answers 403 for anyone else and
 * 404 for an erased member. Served by loyalty-api in full mode only; elsewhere the page says it is unavailable.
 */
export function LoyaltyPage() {
  const { id = '' } = useParams();
  const validId = isUuid(id);
  const { t } = useTranslation('loyalty');
  const { session } = useAuth();
  // Back to the first page when another guest's page is opened (the route component is reused).
  const [paging, setPaging] = useState({ id, page: 1 });
  const page = paging.id === id ? paging.page : 1;
  const setPage = (next: number) => {
    setPaging({ id, page: next });
  };
  const own = session?.guestId === id;
  const narrow = useNarrow();

  const member = useQuery<LoyaltyMember, ApiError>({
    queryKey: loyaltyKeys.member(id),
    queryFn: ({ signal }) => getLoyaltyMember(id, { signal }),
    enabled: validId,
    retry: false,
  });
  const tiers = useQuery<Tier[], ApiError>({
    queryKey: loyaltyKeys.tiers,
    queryFn: ({ signal }) => getLoyaltyTiers({ signal }),
    staleTime: 10 * 60_000,
    retry: false,
  });
  const ledger = useQuery({
    queryKey: loyaltyKeys.ledger(id, page),
    queryFn: ({ signal }) => getLoyaltyLedger(id, { page, pageSize: PAGE_SIZE }, { signal }),
    enabled: validId && member.isSuccess,
    placeholderData: keepPreviousData,
  });

  const header = (
    <header className={styles.header}>
      <h1 className={styles.title}>{own ? t('titleOwn') : t('titleStaff')}</h1>
      <p className={styles.subtitle}>{own ? t('subtitle') : t('subtitleStaff', { id })}</p>
      <Link to={`/guest/${id}`}>{t('backToBookings')}</Link>
    </header>
  );

  const error = member.error;
  if (!validId || error?.code === MEMBER_ERASED) {
    return (
      <Result
        status="404"
        title={<h1 className={styles.problemTitle}>{t('notFound.title')}</h1>}
        subTitle={t('notFound.body')}
        extra={<Link to={validId ? `/guest/${id}` : '/search'}>{validId ? t('backToBookings') : t('toSearch')}</Link>}
      />
    );
  }
  if (error?.status === 403) {
    return (
      <Result
        status="403"
        title={<h1 className={styles.problemTitle}>{t('forbidden.title')}</h1>}
        subTitle={t('forbidden.body')}
        extra={<Link to={`/guest/${id}`}>{t('backToBookings')}</Link>}
      />
    );
  }
  if (error) {
    const unavailable = isUnavailable(error);
    return (
      <div className={styles.page}>
        {header}
        <Alert
          type={unavailable ? 'warning' : 'error'}
          showIcon
          role="alert"
          title={unavailable ? t('unavailable.title') : `${t('loadFailed')} ${errorMessage(error)}`}
          description={unavailable ? t('unavailable.body') : t('supportId', { ns: 'common', id: error.correlationId })}
          action={unavailable ? undefined : <Button onClick={() => void member.refetch()}>{t('retry')}</Button>}
        />
      </div>
    );
  }

  if (!member.data) {
    return (
      <div className={styles.page}>
        {header}
        <div aria-busy="true">
          <p role="status" className={styles.visuallyHidden}>
            {t('loading')}
          </p>
          <Skeleton active paragraph={{ rows: 4 }} />
        </div>
      </div>
    );
  }

  return (
    <div className={styles.page}>
      {header}
      <Summary member={member.data} />
      {tiers.error && !isUnavailable(tiers.error) ? (
        <Alert
          type="error"
          showIcon
          role="alert"
          title={`${t('tiers.loadFailed')} ${errorMessage(tiers.error)}`}
          action={<Button onClick={() => void tiers.refetch()}>{t('retry')}</Button>}
        />
      ) : (
        <TierList tiers={tiers.data ?? []} current={member.data.tier?.tier ?? null} />
      )}
      <Card title={<h2 className={styles.cardTitle}>{t('ledger.title')}</h2>}>
        {ledger.error ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={`${t('loadFailed')} ${errorMessage(ledger.error)}`}
            action={<Button onClick={() => void ledger.refetch()}>{t('retry')}</Button>}
          />
        ) : !ledger.data ? (
          <div aria-busy="true">
            <p role="status" className={styles.visuallyHidden}>
              {t('ledger.loading')}
            </p>
            <Skeleton active title={false} paragraph={{ rows: 3 }} />
          </div>
        ) : ledger.data.total === 0 ? (
          <p className={styles.empty}>{t('ledger.empty')}</p>
        ) : (
          <>
            <ul className={styles.ledger} aria-label={t('ledger.title')} aria-busy={ledger.isFetching}>
              {ledger.data.items.map((entry) => (
                <LedgerRow key={entry.id} entry={entry} />
              ))}
            </ul>
            {ledger.data.total > PAGE_SIZE && (
              <Pagination
                className={styles.pagination}
                current={page}
                pageSize={PAGE_SIZE}
                total={Math.min(ledger.data.total, PAGE_SIZE * 10_000)}
                showSizeChanger={false}
                showLessItems
                simple={narrow}
                onChange={setPage}
              />
            )}
            <p role="status" className={styles.visuallyHidden}>
              {ledger.data.total > PAGE_SIZE
                ? t('ledger.page', {
                    page,
                    pages: Math.ceil(Math.min(ledger.data.total, PAGE_SIZE * 10_000) / PAGE_SIZE),
                  })
                : ''}
            </p>
          </>
        )}
      </Card>
    </div>
  );
}

/** Below AntD's `sm` breakpoint the pagination is the compact "1 / 3" form, so it fits at 360 px. */
function useNarrow(): boolean {
  const screens = Grid.useBreakpoint();
  return screens.sm === false;
}

function usePoints() {
  const { i18n } = useTranslation();
  const formatter = new Intl.NumberFormat(i18n.language, { maximumFractionDigits: 0 });
  return (value: number) => formatter.format(value);
}

function Summary({ member }: { readonly member: LoyaltyMember }) {
  const { t } = useTranslation('loyalty');
  const points = usePoints();
  const tier = member.tier;
  const next = member.nextTier;
  const progress =
    next && member.pointsToNextTier !== null
      ? Math.max(0, Math.min(100, Math.floor((member.pointsBalance / next.minPoints) * 100)))
      : 100;

  return (
    <Card>
      <section aria-labelledby="loyalty-summary" className={styles.summary}>
        <h2 id="loyalty-summary" className={styles.cardTitle}>
          {t('summary.title')}
        </h2>
        <p className={styles.tierLine}>
          {tier ? (
            <Tag className={`${styles.tierTag} ${styles[`tier${tier.tier}`]}`}>{t(`tier.${tier.tier}`)}</Tag>
          ) : (
            <Tag className={styles.tierTag}>{t('tier.none')}</Tag>
          )}
        </p>
        <dl className={styles.figures}>
          <div>
            <dt>{t('summary.balance')}</dt>
            <dd>{points(member.pointsBalance)}</dd>
          </div>
          <div>
            <dt>{t('summary.pending')}</dt>
            <dd>{points(member.pendingPoints)}</dd>
          </div>
        </dl>
        {member.pendingPoints > 0 && <p className={styles.hint}>{t('summary.pendingHint')}</p>}
        {next && member.pointsToNextTier !== null ? (
          <div>
            <p className={styles.hint}>
              {t('summary.toNext', {
                count: member.pointsToNextTier,
                points: points(member.pointsToNextTier),
                tier: t(`tier.${next.tier}`),
              })}
            </p>
            <Progress
              percent={progress}
              showInfo={false}
              aria-label={t('summary.progressLabel', { tier: t(`tier.${next.tier}`) })}
            />
          </div>
        ) : (
          <p className={styles.hint}>{t('summary.top')}</p>
        )}
        {tier && (
          <ul className={styles.benefits} aria-label={t('summary.benefits')}>
            <li>{t('benefit.discount', { percent: tier.discountPercent })}</li>
            {tier.lateCheckout && <li>{t('benefit.lateCheckout')}</li>}
          </ul>
        )}
      </section>
    </Card>
  );
}

function TierList({ tiers, current }: { readonly tiers: readonly Tier[]; readonly current: Tier['tier'] | null }) {
  const { t } = useTranslation('loyalty');
  const points = usePoints();
  if (tiers.length === 0) return null;
  return (
    <Card title={<h2 className={styles.cardTitle}>{t('tiers.title')}</h2>}>
      <ul className={styles.tiers}>
        {tiers.map((tier) => (
          <li key={tier.tier} className={styles.tierItem} aria-current={tier.tier === current ? 'true' : undefined}>
            <strong>
              {t(`tier.${tier.tier}`)}
              {tier.tier === current && <Tag className={styles.currentTag}>{t('tiers.current')}</Tag>}
            </strong>
            <span>{t('tiers.from', { count: tier.minPoints, points: points(tier.minPoints) })}</span>
            <span>
              {t('benefit.discount', { percent: tier.discountPercent })}
              {tier.lateCheckout ? ` · ${t('benefit.lateCheckout')}` : ''}
            </span>
          </li>
        ))}
      </ul>
    </Card>
  );
}

function LedgerRow({ entry }: { readonly entry: LedgerEntry }) {
  const { t } = useTranslation('loyalty');
  const points = usePoints();
  const sign = entry.points > 0 ? '+' : '−';
  return (
    <li className={styles.entry}>
      <span className={styles.entryHead}>
        <strong>{t(`kind.${entry.kind}`)}</strong>
        <strong className={entry.points > 0 ? styles.credit : styles.debit} dir="ltr">
          {sign}
          {points(Math.abs(entry.points))}
        </strong>
      </span>
      <span className={styles.entryBody}>
        <span>{formatInstant(entry.occurredAt)}</span>
        {entry.reasonCode && <span>{t(`reason.${entry.reasonCode}`)}</span>}
        {entry.bookingId && isUuid(entry.bookingId) && (
          <Link to={`/booking/${entry.bookingId}`}>{t('ledger.booking')}</Link>
        )}
        {entry.pending && entry.stayCheckOut && (
          <Tag>{t('ledger.pending', { date: formatStayDate(entry.stayCheckOut) })}</Tag>
        )}
      </span>
    </li>
  );
}
