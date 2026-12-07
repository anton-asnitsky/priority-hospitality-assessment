import { isApiError } from '../../api/problem.ts';
import { i18n } from '../../i18n/index.ts';
import type errors from '../../i18n/locales/en/errors.json';

type ErrorCode = keyof typeof errors;

const SAFE_CODE = /^[a-z0-9_]{1,64}$/;

/** Server messages are never shown raw (frontend.md section 8): codes map to copy, with a generic fallback. */
export function errorMessage(error: unknown): string {
  return codeMessage(isApiError(error) ? error.code : 'generic');
}

/** UI copy for a stable API code (also the per-field `errorCodes` of a 400); unknown codes get the generic text. */
export function codeMessage(code: string): string {
  // Only plain codes: i18next reads `:` and `.` as namespace and key separators, so a hostile code could pick any UI string.
  const known = SAFE_CODE.test(code) && i18n.exists(code, { ns: 'errors' }) ? (code as ErrorCode) : 'generic';
  return i18n.t(known, { ns: 'errors' });
}
