// End-of-test output shared by every scenario: the raw k6 summary as JSON (for tooling), a Markdown table (for
// docs/quality/performance.md and the CI job summary) and a short text block on stdout.
import { RESULTS_DIR, RUN_LABEL } from './config.js';

export const TREND_STATS = ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max', 'count'];

/** Thresholds that only make k6 keep per-operation sub-metrics (no budget of their own). */
export function track(names) {
  const t = {};
  for (const n of names) t[`http_req_duration{name:${n}}`] = ['max>=0'];
  return t;
}

const ms = (v) => (v === undefined || v === null ? '-' : `${v.toFixed(1)}`);

function row(name, metric) {
  const v = metric.values;
  const thresholds = metric.thresholds || {};
  const real = Object.keys(thresholds).filter((k) => k !== 'max>=0');
  const verdict = real.length === 0 ? '' : real.map((k) => `${thresholds[k].ok ? 'pass' : '**FAIL**'} \`${k}\``).join('<br>');
  if (metric.type === 'trend') {
    return `| \`${name}\` | ${v.count ?? '-'} | ${ms(v.med)} | ${ms(v['p(95)'])} | ${ms(v['p(99)'])} | ${ms(v.max)} | ${verdict} |`;
  }
  if (metric.type === 'rate') {
    return `| \`${name}\` | ${v.passes + v.fails} | rate ${(v.rate * 100).toFixed(2)} % | | | | ${verdict} |`;
  }
  return `| \`${name}\` | ${v.count ?? v.value} | ${v.rate !== undefined ? `${v.rate.toFixed(1)}/s` : ''} | | | | ${verdict} |`;
}

/** Markdown for one scenario: every metric that has a threshold, plus request totals. */
export function markdown(scenario, data) {
  const title = RUN_LABEL ? `${scenario} (${RUN_LABEL})` : scenario;
  const m = data.metrics;
  const lines = [
    `### ${title}`,
    '',
    `Duration ${(data.state.testRunDurationMs / 1000).toFixed(0)} s, ${m.http_reqs ? m.http_reqs.values.count : 0} requests ` +
      `(${m.http_reqs ? m.http_reqs.values.rate.toFixed(1) : 0}/s), ` +
      `failed ${m.http_req_failed ? (m.http_req_failed.values.rate * 100).toFixed(2) : 0} %, ` +
      `checks ${m.checks ? (m.checks.values.rate * 100).toFixed(2) : '-'} %.`,
    '',
    '| Metric | Count | p50 (ms) | p95 (ms) | p99 (ms) | max (ms) | Threshold |',
    '|--------|-------|----------|----------|----------|----------|-----------|',
  ];
  const names = Object.keys(m)
    .filter((k) => m[k].thresholds)
    .sort();
  for (const k of names) lines.push(row(k, m[k]));
  const failed = names.some((k) => Object.values(m[k].thresholds).some((t) => !t.ok));
  lines.push('', `Thresholds: ${failed ? '**at least one failed**' : 'all passed'}.`, '');
  return { text: lines.join('\n'), failed };
}

/** handleSummary body: writes <results>/<scenario>[-label].json (without setup data) and .md, prints the Markdown. */
export function summarize(scenario, data) {
  // setup() returns the access tokens: never write them to a file that may be uploaded (security review S1).
  delete data.setup_data;
  const base = `${RESULTS_DIR}/${scenario}${RUN_LABEL ? `-${RUN_LABEL}` : ''}`;
  const md = markdown(scenario, data);
  return {
    [`${base}.json`]: JSON.stringify(data, null, 2),
    [`${base}.md`]: md.text,
    stdout: `\n${md.text}\n`,
  };
}
