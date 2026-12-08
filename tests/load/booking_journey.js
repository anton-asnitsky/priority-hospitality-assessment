// booking_journey (deployment view 8.2): 10 journeys a second for 5 minutes. Each one, as guest1 or guest2 (tokens
// issued once in setup()): search -> book a room from the result -> read it -> list the guest's bookings -> move the
// check-out a night later -> cancel. Cancelling keeps the inventory stable for the next run. Stays are 1-3 nights
// 200-520 days ahead, away from the seeded first 180 days, so concurrent journeys rarely want the same room; when
// they do, the 409 is the expected answer (counted in `expected_conflicts`, not a failure).
//   k6 run booking_journey.js
import { check } from 'k6';
import exec from 'k6/execution';
import { Counter, Trend } from 'k6/metrics';
import { USERS } from './lib/config.js';
import { isoDay, pick } from './lib/dates.js';
import { warmUp, login, searchAvailability, createBooking, getBooking, updateBooking, cancelBooking, guestBookings } from './lib/api.js';
import { summarize, TREND_STATS } from './lib/summary.js';

const RATE = parseInt(__ENV.RATE || '10', 10);
const DURATION = __ENV.DURATION || '5m';

const conflicts = new Counter('expected_conflicts');
const journeys = new Counter('journeys_completed');
const journeyTime = new Trend('journey_duration', true);

export const options = {
  scenarios: {
    booking_journey: {
      executor: 'constant-arrival-rate',
      rate: RATE,
      timeUnit: '1s',
      duration: DURATION,
      preAllocatedVUs: 40,
      maxVUs: 150,
    },
  },
  summaryTrendStats: TREND_STATS,
  // Sign-in is limited to 5 a minute per IP and per user (F-11): setup() may wait for Retry-After.
  setupTimeout: '3m',
  // Budget (deployment view 8.1).
  thresholds: {
    'http_req_duration{name:availability}': ['p(95)<200', 'p(99)<500'],
    'http_req_duration{name:create_booking}': ['p(95)<300', 'p(99)<800'],
    'http_req_duration{name:get_booking}': ['p(95)<150', 'p(99)<300'],
    'http_req_duration{name:guest_bookings}': ['p(95)<150', 'p(99)<300'],
    'http_req_duration{name:update_booking}': ['p(95)<300', 'p(99)<800'],
    'http_req_duration{name:cancel_booking}': ['p(95)<300', 'p(99)<800'],
    http_req_failed: ['rate<0.005'],
    checks: ['rate>0.995'],
    dropped_iterations: ['count<1'],
    expected_conflicts: ['count>=0'],
    journeys_completed: ['count>0'],
  },
};

export function setup() {
  const users = [login(USERS.guest1), login(USERS.guest2)];
  users.forEach(warmUp);
  return { users };
}

export default function (data) {
  const user = data.users[exec.scenario.iterationInTest % 2];
  const start = 200 + Math.floor(Math.random() * 320);
  const nights = 1 + Math.floor(Math.random() * 3);
  const range = { checkIn: isoDay(start), checkOut: isoDay(start + nights) };
  const begin = Date.now();

  const search = searchAvailability(range, user.token);
  if (!check(search, { 'search 200': (r) => r.status === 200 })) return;
  const rooms = search.json('rooms');
  if (rooms.length === 0) {
    conflicts.add(1, { step: 'search' });
    return;
  }
  const roomId = pick(rooms).roomId;

  const created = createBooking(user.token, { roomId, checkIn: range.checkIn, checkOut: range.checkOut });
  if (created.status === 409) {
    conflicts.add(1, { step: 'create' });
    return;
  }
  if (!check(created, { 'create 201': (r) => r.status === 201 })) return;
  const id = created.json('id');

  check(getBooking(user.token, id), { 'get 200': (r) => r.status === 200 });
  check(guestBookings(user.token, user.guestId, 'pageSize=20'), { 'history 200': (r) => r.status === 200 });

  const moved = updateBooking(user.token, id, { roomId, checkIn: range.checkIn, checkOut: isoDay(start + nights + 1) });
  if (moved.status === 409) conflicts.add(1, { step: 'update' });
  else check(moved, { 'update 200': (r) => r.status === 200 });

  check(cancelBooking(user.token, id), { 'cancel 204': (r) => r.status === 204 });
  journeys.add(1);
  journeyTime.add(Date.now() - begin);
}

export function handleSummary(data) {
  return summarize('booking_journey', data);
}
