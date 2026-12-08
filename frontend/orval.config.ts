import { defineConfig } from 'orval';

// F-20 (D-15): the typed client is generated from the API contract and never edited by hand.
// `npm run api:generate` rewrites src/api/generated; CI regenerates and fails on any diff.
export default defineConfig({
  booking: {
    input: { target: '../docs/api/openapi.yaml' },
    output: {
      mode: 'tags-split',
      target: 'src/api/generated/endpoints.ts',
      schemas: 'src/api/generated/model',
      client: 'react-query',
      httpClient: 'fetch',
      clean: true,
      formatter: 'prettier',
      override: {
        mutator: { path: 'src/api/http.ts', name: 'apiFetch' },
        query: { signal: true },
        // Hooks return the body; errors are thrown by the mutator as ApiProblem (src/api/problem.ts).
        fetch: { includeHttpResponseReturnType: false },
      },
    },
  },
  // F-68: analytics-api's own contract (Staff/Admin dashboard), in its own folder so each target can clean its output.
  analytics: {
    input: { target: '../docs/api/analytics-api.yaml' },
    output: {
      mode: 'single',
      target: 'src/api/generated-analytics/analytics.ts',
      schemas: 'src/api/generated-analytics/model',
      client: 'fetch',
      clean: true,
      formatter: 'prettier',
      override: {
        mutator: { path: 'src/api/http.ts', name: 'apiFetch' },
        fetch: { includeHttpResponseReturnType: false },
      },
    },
  },
  // F-71: loyalty-api's own contract (points, tiers, ledger), in its own folder like analytics.
  loyalty: {
    input: { target: '../docs/api/loyalty-api.yaml' },
    output: {
      mode: 'single',
      target: 'src/api/generated-loyalty/loyalty.ts',
      schemas: 'src/api/generated-loyalty/model',
      client: 'fetch',
      clean: true,
      formatter: 'prettier',
      override: {
        mutator: { path: 'src/api/http.ts', name: 'apiFetch' },
        fetch: { includeHttpResponseReturnType: false },
      },
    },
  },
});
