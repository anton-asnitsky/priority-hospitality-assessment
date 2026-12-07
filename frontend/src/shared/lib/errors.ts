import { isApiError } from '../../api/problem.ts';
import { i18n } from '../../i18n/index.ts';
import type errors from '../../i18n/locales/en/errors.json';

type ErrorCode = keyof typeof errors;

/** Server messages are never shown raw (frontend.md section 8): codes map to copy, with a generic fallback. */
export function errorMessage(error: unknown): string {
  const code = isApiError(error) ? error.code : 'generic';
  const known = i18n.exists(code, { ns: 'errors' }) ? (code as ErrorCode) : 'generic';
  return i18n.t(known, { ns: 'errors' });
}
