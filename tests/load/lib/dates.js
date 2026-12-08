// Stay dates for the scenarios. The API takes hotel-local calendar dates (D-09, Asia/Jerusalem by default) that must be
// today or later and at most 18 months ahead, with at most 30 nights. Offsets start at day 2 from today in UTC, so they
// are never "in the past" in any hotel time zone up to UTC+14.

const DAY_MS = 24 * 60 * 60 * 1000;

/** Today (UTC) plus `days`, as yyyy-MM-dd. */
export function isoDay(days) {
  const now = new Date();
  const utcMidnight = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate());
  return new Date(utcMidnight + days * DAY_MS).toISOString().slice(0, 10);
}

/** Small deterministic PRNG (mulberry32) so every VU builds the same pools and the seed plan is repeatable. */
export function prng(seed) {
  let a = seed >>> 0;
  return function next() {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/**
 * A pool of `size` realistic search ranges (1-7 nights) within the first `horizonDays` days. Index 0 is the most
 * popular range: pick with `zipfIndex` so a few ranges are searched often (cache hits) and most rarely (misses).
 */
export function rangePool(size, horizonDays, seed) {
  const rnd = prng(seed);
  const pool = [];
  for (let i = 0; i < size; i++) {
    const start = 2 + Math.floor(rnd() * horizonDays);
    const nights = 1 + Math.floor(rnd() * 7);
    pool.push({ checkIn: isoDay(start), checkOut: isoDay(start + nights) });
  }
  return pool;
}

/** Cumulative Zipf weights (exponent s) for `n` items, for `zipfIndex`. */
export function zipfTable(n, s) {
  const weights = [];
  let total = 0;
  for (let k = 1; k <= n; k++) {
    total += 1 / Math.pow(k, s);
    weights.push(total);
  }
  return weights.map((w) => w / total);
}

/** An index in [0, n) drawn from a cumulative table built by `zipfTable`. */
export function zipfIndex(table) {
  const r = Math.random();
  let lo = 0;
  let hi = table.length - 1;
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (table[mid] < r) lo = mid + 1;
    else hi = mid;
  }
  return lo;
}

/** A uniformly random element. */
export function pick(items) {
  return items[Math.floor(Math.random() * items.length)];
}
