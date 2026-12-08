// rate_limit (deployment view 8.2): one client, 40 anonymous searches in 50 s, against the DEFAULT limits (run without
// deploy/loadtest/compose.loadtest.yaml). The availability policy allows 30 a minute per IP (F-46, ADR 0016): the
// first 30 get 200, the other 10 get 429 with a Retry-After header.
//   k6 run rate_limit.js
import { check, sleep } from 'k6';
import { Counter } from 'k6/metrics';
import { isoDay } from './lib/dates.js';
import { searchAvailability } from './lib/api.js';
import { summarize, TREND_STATS } from './lib/summary.js';

const LIMIT = parseInt(__ENV.LIMIT || '30', 10);
const TOTAL = LIMIT + 10;

const allowed = new Counter('rate_limit_allowed');
const limited = new Counter('rate_limit_rejected');

export const options = {
  scenarios: {
    // Exactly TOTAL requests, 1.25 s apart (an arrival-rate executor can start one more at the boundary).
    rate_limit: { executor: 'shared-iterations', vus: 1, iterations: TOTAL, maxDuration: '2m' },
  },
  summaryTrendStats: TREND_STATS,
  thresholds: {
    rate_limit_allowed: [`count==${LIMIT}`],
    rate_limit_rejected: [`count==${TOTAL - LIMIT}`],
    checks: ['rate==1'],
  },
};

const RANGE = { checkIn: isoDay(30), checkOut: isoDay(32) };

export default function () {
  const res = searchAvailability(RANGE, null, { expected: [200, 429] });
  if (res.status === 200) allowed.add(1);
  if (res.status === 429) {
    limited.add(1);
    check(res, {
      '429 has Retry-After': (r) => parseInt(r.headers['Retry-After'] || '0', 10) > 0,
      '429 is ProblemDetails': (r) => (r.headers['Content-Type'] || '').startsWith('application/problem+json'),
    });
  }
  check(res, { '200 or 429': (r) => r.status === 200 || r.status === 429 });
  sleep(1.25);
}

export function handleSummary(data) {
  return summarize('rate_limit', data);
}
