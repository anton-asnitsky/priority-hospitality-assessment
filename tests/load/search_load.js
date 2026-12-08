// search_load (deployment view 8.2): 0 -> 50 VUs over 1 min, hold 3 min, ramp down 30 s, anonymous availability
// searches with 0.5-1.5 s think time. Dates come from a pool of 200 ranges in the next 180 days, Zipf-skewed so a few
// are popular and a cache hit ratio emerges. Run twice: CACHE=on (deploy/full.env) and CACHE=off (booking-api started
// with REDIS_HOST empty), to show the Redis cache's effect (F-51).
//   k6 run -e CACHE=on search_load.js
import { check, sleep } from 'k6';
import { rangePool, zipfTable, zipfIndex } from './lib/dates.js';
import { searchAvailability } from './lib/api.js';
import { summarize, TREND_STATS } from './lib/summary.js';

const CACHE = (__ENV.CACHE || 'on').toLowerCase();
const VUS = parseInt(__ENV.VUS || '50', 10);
const HOLD = __ENV.HOLD || '3m';

const POOL = rangePool(200, 180, 42);
const ZIPF = zipfTable(POOL.length, 1.1);

// Budget (deployment view 8.1): warm cache p95 < 50 ms / p99 < 150 ms; cache off p95 < 200 ms / p99 < 500 ms.
const BUDGET = CACHE === 'off' ? ['p(95)<200', 'p(99)<500'] : ['p(95)<50', 'p(99)<150'];

export const options = {
  scenarios: {
    search_load: {
      executor: 'ramping-vus',
      startVUs: 0,
      stages: [
        { duration: '1m', target: VUS },
        { duration: HOLD, target: VUS },
        { duration: '30s', target: 0 },
      ],
      gracefulRampDown: '10s',
    },
  },
  summaryTrendStats: TREND_STATS,
  thresholds: {
    'http_req_duration{name:availability}': BUDGET,
    http_req_failed: ['rate<0.001'],
    checks: ['rate>0.999'],
  },
};

export default function () {
  const range = POOL[zipfIndex(ZIPF)];
  const res = searchAvailability(range);
  check(res, { 'availability 200': (r) => r.status === 200 });
  sleep(0.5 + Math.random());
}

export function handleSummary(data) {
  return summarize(`search_load-cache-${CACHE}`, data);
}
