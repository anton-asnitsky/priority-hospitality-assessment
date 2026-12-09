import { MutationCache, QueryCache, QueryClient } from '@tanstack/react-query';
import { isApiError } from '../api/problem.ts';

type Notifier = (error: unknown) => void;
let notify: Notifier = () => undefined;

/** The AntD-aware notifier is registered by <GlobalErrorNotifier> once the AntD App context exists. */
export function setGlobalErrorNotifier(notifier: Notifier | null): void {
  notify = notifier ?? (() => undefined);
}

/** Network failures, timeouts and 5xx are shown globally; 4xx are handled by the page or form that asked. */
function reportTransient(error: unknown): void {
  if (isApiError(error) && error.isTransient) notify(error);
}

const MAX_RETRIES = 2;

/** TanStack Query defaults from frontend.md section 3. */
export function createQueryClient(): QueryClient {
  return new QueryClient({
    // A query with `meta.silent` (F-72 hotel list) degrades quietly: its page has a fallback, so no global notice.
    queryCache: new QueryCache({
      onError: (error, query) => {
        if (query.meta?.silent !== true) reportTransient(error);
      },
    }),
    mutationCache: new MutationCache({ onError: reportTransient }),
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        refetchOnWindowFocus: true,
        // Network and 5xx only: retrying a 4xx gives the same answer.
        retry: (failureCount, error) => isApiError(error) && error.isTransient && failureCount < MAX_RETRIES,
      },
      // Creating a booking is not idempotent before M5's Idempotency-Key: never retried automatically.
      // F-67 (T-30): 'always' so a change made offline fails at once instead of waiting and replaying on reconnect;
      // the pages also disable every change while offline.
      mutations: { retry: false, networkMode: 'always' },
    },
  });
}
