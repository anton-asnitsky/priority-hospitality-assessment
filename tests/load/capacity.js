// capacity (added in F-63, beyond the designed scenarios): how far does availability search go on this machine?
// Open model (arrival rate, no think time), anonymous searches from the same Zipf-skewed pool as search_load, in
// 1-minute steps of 50, 100, 200, 400 and 800 requests a second. Each step is tagged, so the summary shows p95 per
// step; the knee is where p95 leaves the 50 ms warm-cache budget. The run stops early when p95 passes 1 s.
//   k6 run capacity.js            (cache as configured; scripts/load-test.sh runs it with the cache on)
import { check } from 'k6';
import exec from 'k6/execution';
import { rangePool, zipfTable, zipfIndex } from './lib/dates.js';
import { searchAvailability } from './lib/api.js';
import { summarize, TREND_STATS } from './lib/summary.js';

const STEPS = (__ENV.STEPS || '50,100,200,400,800').split(',').map((x) => parseInt(x, 10));
const STEP_SECONDS = parseInt(__ENV.STEP_SECONDS || '60', 10);
const POOL = rangePool(200, 180, 42);
const ZIPF = zipfTable(POOL.length, 1.1);

const stages = [];
for (const rate of STEPS) {
  stages.push({ duration: '5s', target: rate }); // quick ramp to the step
  stages.push({ duration: `${STEP_SECONDS - 5}s`, target: rate });
}

const thresholds = {
  // Abort when the service is clearly saturated; the per-step rows below carry the result.
  'http_req_duration{name:availability}': [{ threshold: 'p(95)<1000', abortOnFail: true, delayAbortEval: '20s' }],
  http_req_failed: ['rate<0.01'],
};
STEPS.forEach((rate) => {
  thresholds[`http_req_duration{name:availability,step:${String(rate).padStart(4, '0')}rps}`] = ['max>=0'];
});

export const options = {
  scenarios: {
    capacity: {
      executor: 'ramping-arrival-rate',
      startRate: STEPS[0],
      timeUnit: '1s',
      stages,
      preAllocatedVUs: 50,
      maxVUs: 400,
    },
  },
  summaryTrendStats: TREND_STATS,
  thresholds,
};

export default function () {
  const elapsed = (Date.now() - exec.scenario.startTime) / 1000;
  const index = Math.min(STEPS.length - 1, Math.floor(elapsed / STEP_SECONDS));
  const step = `${String(STEPS[index]).padStart(4, '0')}rps`;
  const res = searchAvailability(POOL[zipfIndex(ZIPF)], null, { tags: { step } });
  check(res, { 'availability 200': (r) => r.status === 200 });
}

export function handleSummary(data) {
  return summarize('capacity', data);
}
