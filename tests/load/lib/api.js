// Thin client for the Booking API (docs/api/openapi.yaml) as k6 requests. Every request carries a `name` tag, so
// thresholds and the summary are per operation, and its own list of expected statuses: an expected 409 (room taken)
// is not counted in `http_req_failed`.
import http from 'k6/http';
import { sleep } from 'k6';
import { BASE_URL } from './config.js';

const JSON_HEADERS = { 'Content-Type': 'application/json' };

function params(name, token, expected, extraHeaders, extraTags) {
  const headers = Object.assign({}, JSON_HEADERS, extraHeaders || {});
  if (token) headers.Authorization = `Bearer ${token}`;
  return {
    headers,
    tags: Object.assign({ name }, extraTags || {}),
    responseCallback: http.expectedStatuses(...expected),
  };
}

/**
 * POST /api/auth/token. The token endpoint allows 5 attempts a minute per IP and per username (F-11, RR-01), so a 429
 * is waited out using Retry-After (scenarios sign in once, in setup()). Returns { token, guestId, role }.
 */
export function login(user) {
  for (let attempt = 0; attempt < 5; attempt++) {
    const res = http.post(
      `${BASE_URL}/api/auth/token`,
      JSON.stringify({ username: user.username, password: user.password }),
      params('token', null, [200, 429]),
    );
    if (res.status === 200) {
      const body = res.json();
      return { token: body.accessToken, guestId: body.guestId, role: body.role };
    }
    if (res.status === 429) {
      const wait = parseInt(res.headers['Retry-After'] || '15', 10);
      sleep(Math.min(Math.max(wait, 1), 65));
      continue;
    }
    break;
  }
  throw new Error(`sign-in failed for ${user.username}`);
}

/** GET /api/rooms/availability (anonymous unless a token is given). */
export function searchAvailability(range, token, extra) {
  const query = `checkin=${range.checkIn}&checkout=${range.checkOut}`;
  return http.get(
    `${BASE_URL}/api/rooms/availability?${query}`,
    params((extra && extra.name) || 'availability', token, (extra && extra.expected) || [200], null, extra && extra.tags),
  );
}

/** POST /api/bookings; 409 (room taken) is expected under concurrency. */
export function createBooking(token, body, extra) {
  return http.post(
    `${BASE_URL}/api/bookings`,
    JSON.stringify(body),
    params((extra && extra.name) || 'create_booking', token, [201, 409], extra && extra.headers),
  );
}

export function getBooking(token, id) {
  return http.get(`${BASE_URL}/api/bookings/${id}`, params('get_booking', token, [200]));
}

/** PUT /api/bookings/{id}; 409 when the new dates are taken. */
export function updateBooking(token, id, body) {
  return http.put(`${BASE_URL}/api/bookings/${id}`, JSON.stringify(body), params('update_booking', token, [200, 409]));
}

export function cancelBooking(token, id) {
  return http.del(`${BASE_URL}/api/bookings/${id}`, null, params('cancel_booking', token, [204]));
}

export function guestBookings(token, guestId, query) {
  const q = query ? `?${query}` : '';
  return http.get(`${BASE_URL}/api/guests/${guestId}/bookings${q}`, params('guest_bookings', token, [200]));
}

/**
 * One authenticated request before the load starts, so the gateway has fetched booking-api's signing key (finding P-4:
 * while that first fetch is in flight, concurrent requests with the new key id get 401).
 */
export function warmUp(session) {
  for (let attempt = 0; attempt < 10; attempt++) {
    const res = http.get(`${BASE_URL}/api/bookings/00000000-0000-0000-0000-000000000000`, params('warm_up', session.token, [401, 403, 404]));
    if (res.status !== 401) return;
    sleep(1);
  }
  throw new Error('the gateway kept refusing a fresh token');
}
