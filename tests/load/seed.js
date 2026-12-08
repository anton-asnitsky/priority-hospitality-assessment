// Dataset for the load runs (deployment view 8.1): fills the next 180 days of the 12 seeded rooms with 1-4 night stays
// and 0-2 free nights between them (about 70 % occupancy, ~550 bookings), booked by staff for the two demo guests.
// Deterministic (fixed PRNG seed): a second run finds every stay taken (409) and adds nothing.
//   k6 run seed.js
import { check } from 'k6';
import exec from 'k6/execution';
import { Counter } from 'k6/metrics';
import { USERS, ROOM_IDS } from './lib/config.js';
import { prng } from './lib/dates.js';
import { isoDay } from './lib/dates.js';
import { warmUp, login, createBooking } from './lib/api.js';
import { summarize, TREND_STATS } from './lib/summary.js';

const HORIZON_DAYS = parseInt(__ENV.SEED_HORIZON_DAYS || '180', 10);

function buildPlan() {
  const rnd = prng(20261208);
  const plan = [];
  for (const roomId of ROOM_IDS) {
    let day = 2 + Math.floor(rnd() * 3);
    for (;;) {
      const nights = 1 + Math.floor(rnd() * 4);
      if (day + nights > HORIZON_DAYS + 2) break;
      plan.push({ roomId, checkIn: isoDay(day), checkOut: isoDay(day + nights) });
      day += nights + Math.floor(rnd() * 3);
    }
  }
  return plan;
}

const PLAN = buildPlan();

const created = new Counter('seed_created');
const existing = new Counter('seed_already_booked');

export const options = {
  scenarios: {
    seed: { executor: 'shared-iterations', vus: 4, iterations: PLAN.length, maxDuration: '10m' },
  },
  summaryTrendStats: TREND_STATS,
  // Sign-in is limited to 5 a minute per IP and per user (F-11): setup() may wait for Retry-After.
  setupTimeout: '3m',
  thresholds: {
    checks: ['rate==1'],
    http_req_failed: ['rate==0'],
    seed_created: ['count>=0'],
    seed_already_booked: ['count>=0'],
  },
};

export function setup() {
  const staff = login(USERS.staff);
  const g1 = login(USERS.guest1);
  const g2 = login(USERS.guest2);
  [staff, g1, g2].forEach(warmUp);
  return { token: staff.token, guestIds: [g1.guestId, g2.guestId] };
}

export default function (data) {
  const i = exec.scenario.iterationInTest;
  const stay = PLAN[i];
  const res = createBooking(
    data.token,
    { roomId: stay.roomId, checkIn: stay.checkIn, checkOut: stay.checkOut, guestId: data.guestIds[i % 2] },
    { name: 'seed_booking' },
  );
  if (res.status === 201) created.add(1);
  else if (res.status === 409) existing.add(1);
  else console.warn(`seed ${stay.roomId} ${stay.checkIn}..${stay.checkOut}: ${res.status} ${res.body && res.body.slice(0, 200)}`);
  check(res, { 'seed booking 201 or 409': (r) => r.status === 201 || r.status === 409 });
}

export function handleSummary(data) {
  return summarize('seed', data);
}
