// Smoke (deployment view 8.2): one VU calls every Booking API operation once through the gateway, as a guest and as
// staff. All checks must pass. Runs in CI on every pull request (compose-smoke job), with the default rate limits.
//   k6 run smoke.js
import { check, group } from 'k6';
import { USERS } from './lib/config.js';
import { isoDay } from './lib/dates.js';
import { warmUp, login, searchAvailability, createBooking, getBooking, updateBooking, cancelBooking, guestBookings } from './lib/api.js';
import { summarize, track, TREND_STATS } from './lib/summary.js';

const OPS = ['token', 'availability', 'create_booking', 'get_booking', 'update_booking', 'guest_bookings', 'cancel_booking'];

export const options = {
  scenarios: { smoke: { executor: 'shared-iterations', vus: 1, iterations: 1, maxDuration: '2m' } },
  summaryTrendStats: TREND_STATS,
  // Sign-in is limited to 5 a minute per IP and per user (F-11): setup() may wait for Retry-After.
  setupTimeout: '3m',
  thresholds: Object.assign(track(OPS), { checks: ['rate==1'], http_req_failed: ['rate==0'] }),
};

export function setup() {
  const guest = login(USERS.guest1);
  const staff = login(USERS.staff);
  [guest, staff].forEach(warmUp);
  return { guest, staff };
}

export default function (data) {
  const { guest, staff } = data;
  // A day far enough out to be free in a fresh or a seeded database; a different one per run day.
  const offset = 540 - (new Date().getUTCDate() % 20);
  const range = { checkIn: isoDay(offset), checkOut: isoDay(offset + 2) };

  let roomId;
  group('search (anonymous)', () => {
    const res = searchAvailability(range);
    check(res, { 'availability 200 with rooms': (r) => r.status === 200 && r.json('rooms').length > 0 });
    roomId = res.json('rooms.0.roomId');
  });

  let id;
  group('guest books, reads, changes and cancels', () => {
    const created = createBooking(guest.token, { roomId, checkIn: range.checkIn, checkOut: range.checkOut });
    check(created, { 'create 201': (r) => r.status === 201 });
    id = created.json('id');

    check(getBooking(guest.token, id), { 'get 200': (r) => r.status === 200 && r.json('status') === 'Confirmed' });
    check(getBooking(staff.token, id), { 'staff get 200': (r) => r.status === 200 });

    const moved = updateBooking(guest.token, id, { roomId, checkIn: range.checkIn, checkOut: isoDay(offset + 3) });
    check(moved, { 'update 200': (r) => r.status === 200 && r.json('nights') === 3 });

    const history = guestBookings(guest.token, guest.guestId, 'pageSize=5');
    check(history, { 'history 200': (r) => r.status === 200 && r.json('totalCount') >= 1 });

    check(cancelBooking(guest.token, id), { 'cancel 204': (r) => r.status === 204 });
    check(getBooking(guest.token, id), { 'cancelled': (r) => r.json('status') === 'Cancelled' });
  });
}

export function handleSummary(data) {
  return summarize('smoke', data);
}
