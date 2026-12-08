// Shared settings for the k6 scenarios (F-63, deployment view section 8).
// Every value can be overridden with an environment variable: `k6 run -e BASE_URL=... scenario.js`.

/** Entry point: the gateway in full mode (compose service `gateway` on the `edge` network). */
export const BASE_URL = (__ENV.BASE_URL || 'http://gateway:8080').replace(/\/$/, '');

/** Demo users (README, A-05). Public demo passwords; never real credentials. */
export const USERS = {
  guest1: { username: 'guest1', password: __ENV.GUEST1_PASSWORD || 'guest1-demo' },
  guest2: { username: 'guest2', password: __ENV.GUEST2_PASSWORD || 'guest2-demo' },
  staff: { username: 'staff', password: __ENV.STAFF_PASSWORD || 'staff-demo' },
};

/** Seeded rooms (SeedData.Rooms): ids 1-12, Standard 1-4, Deluxe 5-8, Suite 9-12. */
export const ROOM_IDS = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];

/** Where k6 writes its summaries (bind mount of tests/load/results in compose). */
export const RESULTS_DIR = (__ENV.RESULTS_DIR || '/results').replace(/\/$/, '');

/** A label for this run, e.g. `cache-on`; part of the result file names. */
export const RUN_LABEL = __ENV.RUN_LABEL || '';

/**
 * p99 thresholds are gated by default (the recorded run). The CI workflow sets GATE_P99=0: on a shared 4-vCPU runner
 * that also runs all 13 containers, the slowest 1 % depends on noisy neighbours; p99 is still reported there.
 */
export const GATE_P99 = (__ENV.GATE_P99 || '1') !== '0';

/** A latency budget: p95 always, p99 when GATE_P99. */
export function budget(p95, p99) {
  return GATE_P99 ? [`p(95)<${p95}`, `p(99)<${p99}`] : [`p(95)<${p95}`];
}
