// contention (deployment view 8.2): 50 VUs send POST /api/bookings for the SAME room and dates at the same moment.
// Load evidence for the double-booking guarantee (ADR 0004 / F-13): exactly one 201 and 49 x 409, and afterwards the
// API shows exactly one active booking for that room and stay (checked in teardown(), which then cancels it).
//   k6 run contention.js
import { check, fail } from 'k6';
import exec from 'k6/execution';
import { Counter } from 'k6/metrics';
import { USERS } from './lib/config.js';
import { isoDay } from './lib/dates.js';
import { warmUp, login, searchAvailability, createBooking, guestBookings, cancelBooking } from './lib/api.js';
import { summarize, TREND_STATS } from './lib/summary.js';

const CONTENDERS = parseInt(__ENV.CONTENDERS || '50', 10);
const ROOM_ID = 12;

const created = new Counter('contention_created');
const rejected = new Counter('contention_conflict');
const other = new Counter('contention_other');

export const options = {
  scenarios: {
    contention: { executor: 'per-vu-iterations', vus: CONTENDERS, iterations: 1, maxDuration: '1m' },
  },
  summaryTrendStats: TREND_STATS,
  // Sign-in is limited to 5 a minute per IP and per user (F-11): setup() may wait for Retry-After.
  setupTimeout: '3m',
  thresholds: {
    contention_created: ['count==1'],
    contention_conflict: [`count==${CONTENDERS - 1}`],
    contention_other: ['count==0'],
    'http_req_duration{name:contended_create}': ['max>=0'],
    checks: ['rate==1'],
  },
};

export function setup() {
  const users = [login(USERS.guest1), login(USERS.guest2)];
  users.forEach(warmUp);
  // Find a 2-night stay, 400+ days ahead, on which room 12 is free (each run takes the next free one).
  for (let offset = 400; offset < 530; offset += 2) {
    const range = { checkIn: isoDay(offset), checkOut: isoDay(offset + 2) };
    const res = searchAvailability(range, null, { name: 'setup_search' });
    if (res.status === 200 && res.json('rooms').some((r) => r.roomId === ROOM_ID)) return { users, range };
  }
  fail('no free stay found for room 12');
}

export default function (data) {
  const user = data.users[exec.vu.idInTest % 2];
  const res = createBooking(
    user.token,
    { roomId: ROOM_ID, checkIn: data.range.checkIn, checkOut: data.range.checkOut },
    { name: 'contended_create' },
  );
  if (res.status === 201) created.add(1);
  else if (res.status === 409) rejected.add(1);
  else other.add(1, { status: String(res.status) });
}

function activeBookings(user, range) {
  const found = [];
  for (let page = 1; page <= 100; page++) {
    const res = guestBookings(user.token, user.guestId, `status=Confirmed&pageSize=100&page=${page}`);
    if (res.status !== 200) break;
    const items = res.json('items');
    for (const b of items) {
      if (b.roomId === ROOM_ID && b.checkIn === range.checkIn && b.checkOut === range.checkOut) found.push(b.id);
    }
    if (items.length < 100) break;
  }
  return found;
}

export function teardown(data) {
  const ids = [];
  for (const user of data.users) for (const id of activeBookings(user, data.range)) ids.push({ user, id });
  check(ids, { 'exactly one active booking for the contended room and stay': (x) => x.length === 1 });
  const after = searchAvailability(data.range, null, { name: 'setup_search' });
  check(after, { 'room no longer offered for that stay': (r) => !r.json('rooms').some((x) => x.roomId === ROOM_ID) });
  for (const b of ids) cancelBooking(b.user.token, b.id);
}

export function handleSummary(data) {
  return summarize('contention', data);
}
