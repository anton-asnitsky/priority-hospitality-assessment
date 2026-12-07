/** RFC 9457 Problem Details as the Booking API sends them (OpenAPI `ProblemDetails` / `ValidationProblemDetails`). */
export interface ApiProblem {
  readonly status: number;
  readonly code: string;
  readonly title?: string;
  readonly detail?: string;
  readonly traceId?: string;
  /** Messages per camelCase field (validation errors only). */
  readonly errors?: Readonly<Record<string, readonly string[]>>;
  /** Stable codes per field, mapped to UI copy by the client (never shown raw). */
  readonly errorCodes?: Readonly<Record<string, readonly string[]>>;
}

/** `http`: the API answered with an error status; `network`: no answer; `timeout`: no answer in time. */
export type ApiErrorKind = 'http' | 'network' | 'timeout';

/** The only error type the API layer throws (frontend.md section 3). */
export class ApiError extends Error {
  readonly kind: ApiErrorKind;
  /** HTTP status, 0 when the request never got an answer. */
  readonly status: number;
  readonly problem: ApiProblem | undefined;
  /** `X-Correlation-ID` sent with the request, shown in error banners for support. */
  readonly correlationId: string;
  /** Seconds from a 429's `Retry-After` header (ADR 0016), when the server sent one. */
  readonly retryAfterSeconds: number | undefined;

  constructor(
    kind: ApiErrorKind,
    status: number,
    correlationId: string,
    problem?: ApiProblem,
    retryAfterSeconds?: number,
  ) {
    // Never the server's text: messages reach consoles and telemetry; the UI maps `code` to its own copy.
    super(kind === 'http' ? `HTTP ${String(status)} ${problem?.code ?? 'unknown_error'}` : `Request failed (${kind})`);
    this.name = 'ApiError';
    this.kind = kind;
    this.status = status;
    this.problem = problem;
    this.correlationId = correlationId;
    this.retryAfterSeconds = retryAfterSeconds;
  }

  /** Stable machine-readable code, e.g. `room_unavailable`; `network_error` / `timeout` without an answer. */
  get code(): string {
    if (this.kind === 'network') return 'network_error';
    if (this.kind === 'timeout') return 'timeout';
    return this.problem?.code ?? 'unknown_error';
  }

  /** No answer, or a server-side failure: worth a retry and a global notification. */
  get isTransient(): boolean {
    return this.kind !== 'http' || this.status >= 500;
  }
}

export function isApiError(error: unknown): error is ApiError {
  return error instanceof ApiError;
}

/** First error code per field, for merging server validation into a form. */
export function fieldErrorCodes(error: unknown): Record<string, string> {
  if (!isApiError(error) || !error.problem?.errorCodes) return {};
  const result: Record<string, string> = {};
  for (const [field, codes] of Object.entries(error.problem.errorCodes)) {
    const first = codes[0];
    if (first) result[field] = first;
  }
  return result;
}

/** Parses a body that claims to be Problem Details; tolerates anything else. */
export function toProblem(status: number, body: unknown): ApiProblem {
  if (typeof body === 'object' && body !== null) {
    const value = body as Partial<Record<keyof ApiProblem, unknown>>;
    return {
      status: typeof value.status === 'number' ? value.status : status,
      code: typeof value.code === 'string' ? value.code : 'unknown_error',
      ...(typeof value.title === 'string' && { title: value.title }),
      ...(typeof value.detail === 'string' && { detail: value.detail }),
      ...(typeof value.traceId === 'string' && { traceId: value.traceId }),
      ...(isStringArrayRecord(value.errors) && { errors: value.errors }),
      ...(isStringArrayRecord(value.errorCodes) && { errorCodes: value.errorCodes }),
    };
  }

  return { status, code: 'unknown_error' };
}

function isStringArrayRecord(value: unknown): value is Record<string, string[]> {
  return (
    typeof value === 'object' &&
    value !== null &&
    Object.values(value).every((codes) => Array.isArray(codes) && codes.every((code) => typeof code === 'string'))
  );
}
