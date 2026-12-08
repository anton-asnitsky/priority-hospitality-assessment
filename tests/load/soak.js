// soak (deployment view 8.2, optional): 20 VUs for 30 minutes, 4 anonymous searches for each booking journey. The
// runner (scripts/load-test.sh) samples container memory before and after; the telemetry report shows p95 over time
// and the RabbitMQ backlog (outbox drains).
//   k6 run -e DURATION=30m soak.js
import { check, sleep } from 'k6';
import exec from 'k6/execution';
import { USERS } from './lib/config.js';
import { isoDay, pick, rangePool, zipfTable, zipfIndex } from './lib/dates.js';
import { warmUp, login, searchAvailability, createBooking, getBooking, cancelBooking } from './lib/api.js';
import { summarize, TREND_STATS } from './lib/summary.js';

const POOL = rangePool(200, 180, 42);
const ZIPF = zipfTable(POOL.length, 1.1);

export const options = {
  scenarios: {
    soak: { executor: 'constant-vus', vus: parseInt(__ENV.VUS || '20', 10), duration: __ENV.DURATION || '30m' },
  },
  summaryTrendStats: TREND_STATS,
  // Sign-in is limited to 5 a minute per IP and per user (F-11): setup() may wait for Retry-After.
  setupTimeout: '3m',
  thresholds: {
    'http_req_duration{name:availability}': ['p(95)<200'],
    'http_req_duration{name:create_booking}': ['p(95)<300'],
    http_req_failed: ['rate<0.001'],
    checks: ['rate>0.999'],
  },
};

export function setup() {
  const users = [login(USERS.guest1), login(USERS.guest2)];
  users.forEach(warmUp);
  return { users };
}

export default function (data) {
  if (exec.scenario.iterationInTest % 5 !== 4) {
    check(searchAvailability(POOL[zipfIndex(ZIPF)]), { 'search 200': (r) => r.status === 200 });
    sleep(0.5 + Math.random());
    return;
  }
  const user = data.users[exec.vu.idInTest % 2];
  const start = 200 + Math.floor(Math.random() * 320);
  const range = { checkIn: isoDay(start), checkOut: isoDay(start + 2) };
  const rooms = searchAvailability(range, user.token).json('rooms') || [];
  if (rooms.length === 0) return;
  const res = createBooking(user.token, { roomId: pick(rooms).roomId, checkIn: range.checkIn, checkOut: range.checkOut });
  if (res.status !== 201) return;
  check(getBooking(user.token, res.json('id')), { 'get 200': (r) => r.status === 200 });
  check(cancelBooking(user.token, res.json('id')), { 'cancel 204': (r) => r.status === 204 });
  sleep(0.5 + Math.random());
}

export function handleSummary(data) {
  return summarize('soak', data);
}
