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
});
